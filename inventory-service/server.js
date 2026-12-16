require('dotenv').config({ quiet: true });
const grpc = require('@grpc/grpc-js');
const protoLoader = require('@grpc/proto-loader');
const { Pool } = require('pg');
const path = require('path');
const { logger, instrument, startMetricsServer } = require('./observability');

const UUID_REGEX = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

function normalizeUuid(value) {
    if (typeof value !== 'string') return null;
    const trimmed = value.trim();
    return UUID_REGEX.test(trimmed) ? trimmed.toLowerCase() : null;
}

// 1. Setup Database Connection Pool
const pool = new Pool({
    user: process.env.DB_USER,
    host: process.env.DB_HOST,
    database: process.env.DB_NAME,
    password: process.env.DB_PASSWORD,
    port: Number(process.env.DB_PORT || 5432),
    max: Number(process.env.DB_POOL_MAX || 20),
    idleTimeoutMillis: 30_000,
    connectionTimeoutMillis: 3_000,
    statement_timeout: 5_000,
});

pool.on('error', err => {
    logger.error(
        { error: err.message, code: err.code },
        'Idle PostgreSQL client lost; the pool will replace it on the next query'
    );
});

// 2. Auto-initialize Database Schema & Constraints (with cold-start retry)
async function initDb(maxAttempts = 5, delayMs = 1500) {
    for (let attempt = 1; attempt <= maxAttempts; attempt++) {
        let client;
        try {
            client = await pool.connect();
            await client.query(`
                CREATE SCHEMA IF NOT EXISTS inventory;

                CREATE TABLE IF NOT EXISTS inventory.stock (
                    product_id UUID PRIMARY KEY,
                    available_quantity INT NOT NULL DEFAULT 0 CHECK (available_quantity >= 0),
                    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
                );

                CREATE TABLE IF NOT EXISTS inventory.reservation_orders (
                    order_id UUID PRIMARY KEY,
                    status TEXT NOT NULL CHECK (status IN ('RESERVED', 'RELEASED')),
                    release_reason TEXT,
                    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                    released_at TIMESTAMPTZ
                );

                CREATE TABLE IF NOT EXISTS inventory.reservations (
                    order_id UUID NOT NULL,
                    product_id UUID NOT NULL,
                    amount INT NOT NULL CHECK (amount > 0),
                    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                    PRIMARY KEY (order_id, product_id)
                );

                -- Ensure existing Docker volumes gain new columns and non-negative invariant safely
                ALTER TABLE inventory.stock
                    ADD COLUMN IF NOT EXISTS updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW();
                ALTER TABLE inventory.reservations
                    ADD COLUMN IF NOT EXISTS created_at TIMESTAMPTZ NOT NULL DEFAULT NOW();

                DO $$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM pg_constraint
                        WHERE conname = 'stock_available_quantity_non_negative'
                    ) THEN
                        ALTER TABLE inventory.stock
                            ADD CONSTRAINT stock_available_quantity_non_negative
                            CHECK (available_quantity >= 0);
                    END IF;
                END $$;

                -- Backfill pre-existing active reservations into reservation_orders
                INSERT INTO inventory.reservation_orders (order_id, status)
                SELECT DISTINCT order_id, 'RESERVED'
                FROM inventory.reservations
                ON CONFLICT (order_id) DO NOTHING;
            `);

            logger.info('Inventory database schema verified');
            return;
        } catch (err) {
            if (attempt === maxAttempts) throw err;
            logger.warn(
                { attempt, maxAttempts, error: err.code || err.message },
                'Waiting for PostgreSQL before retrying schema initialization'
            );
            await new Promise(resolve => setTimeout(resolve, delayMs));
        } finally {
            client?.release();
        }
    }
}

// 3. Load gRPC Contract (inventory.v1)
const PROTO_PATH = path.resolve(__dirname, '../Protos/inventory.proto');
const packageDefinition = protoLoader.loadSync(PROTO_PATH, {
    keepCase: true,
    longs: String,
    enums: String,
    defaults: true,
    oneofs: true,
});
const inventoryProto = grpc.loadPackageDefinition(packageDefinition).inventory.v1;

async function safeRollback(client, log) {
    try {
        await client.query('ROLLBACK');
    } catch (rollbackErr) {
        log.warn({ error: rollbackErr.message }, 'Failed to rollback transaction; discarding client');
        return true; // signal pool to destroy broken connection
    }
    return false;
}

// 4. Implement Contract Methods
async function checkQuantity(call, callback, log = logger) {
    const productId = normalizeUuid(call.request.product_id);
    if (!productId) {
        return callback({
            code: grpc.status.INVALID_ARGUMENT,
            details: 'product_id must be a valid UUID',
        });
    }

    try {
        const res = await pool.query(
            'SELECT available_quantity FROM inventory.stock WHERE product_id = $1',
            [productId]
        );
        const exists = res.rows.length > 0;
        callback(null, {
            item: {
                product_id: productId,
                available_quantity: exists ? res.rows[0].available_quantity : 0,
                exists,
            },
        });
    } catch (err) {
        log.error({ err, productId }, 'CheckQuantity failed');
        callback({ code: grpc.status.INTERNAL, details: 'Failed to check stock quantity' });
    }
}

async function checkQuantities(call, callback, log = logger) {
    const rawIds = call.request.product_ids || [];
    const normalizedSet = new Set();

    for (const rawId of rawIds) {
        const id = normalizeUuid(rawId);
        if (!id) {
            return callback({
                code: grpc.status.INVALID_ARGUMENT,
                details: `Invalid product_id UUID: ${rawId}`,
            });
        }
        normalizedSet.add(id);
    }

    const ids = [...normalizedSet];
    if (ids.length === 0) {
        return callback(null, { items: [] });
    }

    try {
        const res = await pool.query(
            'SELECT product_id, available_quantity FROM inventory.stock WHERE product_id = ANY($1::uuid[])',
            [ids]
        );
        const found = new Map(res.rows.map(r => [r.product_id, r.available_quantity]));

        callback(null, {
            items: ids.map(id => ({
                product_id: id,
                available_quantity: found.get(id) ?? 0,
                exists: found.has(id),
            })),
        });
    } catch (err) {
        log.error({ err, count: ids.length }, 'CheckQuantities failed');
        callback({ code: grpc.status.INTERNAL, details: 'Failed to check stock quantities' });
    }
}

// Atomically reserves all order lines in one transaction (all or nothing).
// Serializes duplicate requests per order_id using an advisory lock and reservation_orders table.
async function reserveItems(call, callback, log = logger) {
    const orderId = normalizeUuid(call.request.order_id);
    if (!orderId) {
        return callback(null, {
            success: false,
            status: 'RESERVATION_STATUS_INVALID_REQUEST',
            message: 'order_id must be a valid UUID',
            shortages: [],
            missing_product_ids: [],
        });
    }

    const rawItems = call.request.items || [];
    if (rawItems.length === 0) {
        return callback(null, {
            success: false,
            status: 'RESERVATION_STATUS_INVALID_REQUEST',
            message: 'Order must contain at least one item',
            shortages: [],
            missing_product_ids: [],
        });
    }

    // Merge duplicate product lines safely before locking
    const totals = new Map();
    for (const item of rawItems) {
        const productId = normalizeUuid(item.product_id);
        const quantity = item.quantity;
        if (!productId || !Number.isInteger(quantity) || quantity <= 0) {
            return callback(null, {
                success: false,
                status: 'RESERVATION_STATUS_INVALID_REQUEST',
                message: `Invalid item entry for product ${item.product_id || '(empty)'}`,
                shortages: [],
                missing_product_ids: [],
            });
        }
        totals.set(productId, (totals.get(productId) || 0) + quantity);
    }

    // Sort product IDs deterministically so concurrent orders always lock rows in the same order
    const productIds = [...totals.keys()].sort();
    const quantities = productIds.map(id => totals.get(id));

    const client = await pool.connect();
    let destroyClient = false;

    try {
        await client.query('BEGIN');

        // Serialize concurrent retries or Reserve/Release races for the SAME order_id
        await client.query('SELECT pg_advisory_xact_lock(hashtextextended($1, 0))', [orderId]);

        const existingOrder = await client.query(
            'SELECT status FROM inventory.reservation_orders WHERE order_id = $1',
            [orderId]
        );

        if (existingOrder.rows.length > 0) {
            const currentStatus = existingOrder.rows[0].status;
            await client.query('COMMIT');

            if (currentStatus === 'RESERVED') {
                return callback(null, {
                    success: true,
                    status: 'RESERVATION_STATUS_ALREADY_RESERVED',
                    message: 'Order stock was already reserved',
                    shortages: [],
                    missing_product_ids: [],
                });
            }

            return callback(null, {
                success: false,
                status: 'RESERVATION_STATUS_INVALID_REQUEST',
                message: 'Order reservation was already released and cannot be re-reserved',
                shortages: [],
                missing_product_ids: [],
            });
        }

        // Lock all involved stock rows in fixed order to prevent deadlocks
        const stockRes = await client.query(
            `SELECT product_id, available_quantity
             FROM inventory.stock
             WHERE product_id = ANY($1::uuid[])
             ORDER BY product_id
             FOR UPDATE`,
            [productIds]
        );
        const available = new Map(stockRes.rows.map(r => [r.product_id, r.available_quantity]));

        const missing = productIds.filter(id => !available.has(id));
        const shortages = productIds
            .filter(id => available.has(id) && available.get(id) < totals.get(id))
            .map(id => ({
                product_id: id,
                requested_quantity: totals.get(id),
                available_quantity: available.get(id),
            }));

        if (missing.length > 0 || shortages.length > 0) {
            await client.query('ROLLBACK');
            const isMissing = missing.length > 0;
            return callback(null, {
                success: false,
                status: isMissing
                    ? 'RESERVATION_STATUS_PRODUCTS_NOT_FOUND'
                    : 'RESERVATION_STATUS_INSUFFICIENT_STOCK',
                message: isMissing ? 'One or more products were not found in inventory' : 'Insufficient stock',
                shortages,
                missing_product_ids: missing,
            });
        }

        await client.query(
            `UPDATE inventory.stock s
             SET available_quantity = s.available_quantity - r.quantity,
                 updated_at = NOW()
             FROM unnest($1::uuid[], $2::int[]) AS r(product_id, quantity)
             WHERE s.product_id = r.product_id`,
            [productIds, quantities]
        );

        await client.query(
            `INSERT INTO inventory.reservation_orders (order_id, status)
             VALUES ($1, 'RESERVED')`,
            [orderId]
        );

        await client.query(
            `INSERT INTO inventory.reservations (order_id, product_id, amount)
             SELECT $1, r.product_id, r.quantity
             FROM unnest($2::uuid[], $3::int[]) AS r(product_id, quantity)`,
            [orderId, productIds, quantities]
        );

        await client.query('COMMIT');
        callback(null, {
            success: true,
            status: 'RESERVATION_STATUS_RESERVED',
            message: 'Reserved successfully',
            shortages: [],
            missing_product_ids: [],
        });
    } catch (err) {
        destroyClient = await safeRollback(client, log);
        log.error({ err, orderId }, 'ReserveItems failed');
        callback({ code: grpc.status.INTERNAL, details: 'Database error while reserving stock' });
    } finally {
        client.release(destroyClient);
    }
}

// Releases all stock reserved for an order in one transaction.
// Idempotent: repeated calls return RELEASE_STATUS_ALREADY_RELEASED without double-restoring stock.
async function releaseOrder(call, callback, log = logger) {
    const orderId = normalizeUuid(call.request.order_id);
    if (!orderId) {
        return callback({
            code: grpc.status.INVALID_ARGUMENT,
            details: 'order_id must be a valid UUID',
        });
    }

    const reason = (call.request.reason || '').trim() || null;
    const client = await pool.connect();
    let destroyClient = false;

    try {
        await client.query('BEGIN');
        await client.query('SELECT pg_advisory_xact_lock(hashtextextended($1, 0))', [orderId]);

        const orderRes = await client.query(
            'SELECT status FROM inventory.reservation_orders WHERE order_id = $1',
            [orderId]
        );

        if (orderRes.rows.length === 0) {
            await client.query('COMMIT');
            return callback(null, {
                success: true,
                status: 'RELEASE_STATUS_NOT_FOUND',
                message: 'No reservation found for this order',
            });
        }

        if (orderRes.rows[0].status === 'RELEASED') {
            await client.query('COMMIT');
            return callback(null, {
                success: true,
                status: 'RELEASE_STATUS_ALREADY_RELEASED',
                message: 'Order stock was already released',
            });
        }

        const reserved = await client.query(
            `SELECT product_id, amount
             FROM inventory.reservations
             WHERE order_id = $1
             ORDER BY product_id
             FOR UPDATE`,
            [orderId]
        );

        if (reserved.rows.length > 0) {
            const productIds = reserved.rows.map(r => r.product_id);
            const quantities = reserved.rows.map(r => r.amount);

            // Lock stock rows in the same ascending order as reserveItems to prevent deadlocks
            await client.query(
                `SELECT 1 FROM inventory.stock
                 WHERE product_id = ANY($1::uuid[])
                 ORDER BY product_id
                 FOR UPDATE`,
                [productIds]
            );

            await client.query(
                `UPDATE inventory.stock s
                 SET available_quantity = s.available_quantity + r.quantity,
                     updated_at = NOW()
                 FROM unnest($1::uuid[], $2::int[]) AS r(product_id, quantity)
                 WHERE s.product_id = r.product_id`,
                [productIds, quantities]
            );

            await client.query('DELETE FROM inventory.reservations WHERE order_id = $1', [orderId]);
        }

        await client.query(
            `UPDATE inventory.reservation_orders
             SET status = 'RELEASED',
                 release_reason = $2,
                 released_at = NOW()
             WHERE order_id = $1`,
            [orderId, reason]
        );

        await client.query('COMMIT');
        log.info({ orderId, reason, lineCount: reserved.rows.length }, 'Order stock released');

        callback(null, {
            success: true,
            status: 'RELEASE_STATUS_RELEASED',
            message: 'Released successfully',
        });
    } catch (err) {
        destroyClient = await safeRollback(client, log);
        log.error({ err, orderId, reason }, 'ReleaseOrder failed');
        callback({ code: grpc.status.INTERNAL, details: 'Database error while releasing stock' });
    } finally {
        client.release(destroyClient);
    }
}

// Idempotent single-statement stock initialization.
async function initializeStock(call, callback, log = logger) {
    const productId = normalizeUuid(call.request.product_id);
    const initialQuantity = call.request.initial_quantity;

    if (!productId || !Number.isInteger(initialQuantity) || initialQuantity < 0) {
        return callback(null, {
            success: false,
            status: 'INITIALIZE_STATUS_INVALID_REQUEST',
            message: 'product_id must be a valid UUID and initial_quantity must be >= 0',
        });
    }

    try {
        const res = await pool.query(
            `INSERT INTO inventory.stock (product_id, available_quantity)
             VALUES ($1, $2)
             ON CONFLICT (product_id) DO NOTHING
             RETURNING product_id`,
            [productId, initialQuantity]
        );

        if (res.rowCount === 0) {
            log.info({ productId }, 'InitializeStock skipped: product already exists');
            return callback(null, {
                success: true,
                status: 'INITIALIZE_STATUS_ALREADY_EXISTS',
                message: 'Stock already initialized for this product',
            });
        }

        log.info({ productId, initialQuantity }, 'Stock initialized');
        callback(null, {
            success: true,
            status: 'INITIALIZE_STATUS_CREATED',
            message: 'Stock initialized successfully',
        });
    } catch (err) {
        log.error({ err, productId }, 'InitializeStock failed');
        callback({ code: grpc.status.INTERNAL, details: 'Database error while initializing stock' });
    }
}

// 5. Start Server & Graceful Shutdown
const server = new grpc.Server();
server.addService(inventoryProto.InventoryService.service, {
    checkQuantity: instrument('CheckQuantity', checkQuantity),
    checkQuantities: instrument('CheckQuantities', checkQuantities),
    reserveItems: instrument('ReserveItems', reserveItems),
    releaseOrder: instrument('ReleaseOrder', releaseOrder),
    initializeStock: instrument('InitializeStock', initializeStock),
});

let metricsServer;
let shuttingDown = false;

initDb()
    .then(() => {
        const bindAddr = `0.0.0.0:${process.env.GRPC_PORT || 50051}`;
        server.bindAsync(bindAddr, grpc.ServerCredentials.createInsecure(), (err, port) => {
            if (err) {
                logger.fatal({ bindAddr, error: err.message }, 'Could not bind the gRPC port');
                pool.end().finally(() => process.exit(1));
                return;
            }
            logger.info({ port }, 'Inventory gRPC Service running');
            metricsServer = startMetricsServer(Number(process.env.METRICS_PORT || 9464));
        });
    })
    .catch(err => {
        logger.fatal(
            { dbHost: process.env.DB_HOST, dbPort: process.env.DB_PORT, error: err.code || err.message },
            'Could not initialize PostgreSQL connection'
        );
        process.exit(1);
    });

process.on('SIGINT', () => gracefulShutdown('SIGINT'));
process.on('SIGTERM', () => gracefulShutdown('SIGTERM'));

function gracefulShutdown(signal) {
    if (shuttingDown) return;
    shuttingDown = true;

    logger.info({ signal }, 'Shutdown signal received; draining gRPC server and database pool');
    metricsServer?.close();

    // Force-exit fallback if a client holds an open HTTP/2 stream
    const forceTimer = setTimeout(() => {
        logger.warn('Graceful shutdown timed out; forcing gRPC server shutdown');
        server.forceShutdown();
        pool.end().finally(() => process.exit(1));
    }, 10_000);
    forceTimer.unref();

    server.tryShutdown(async err => {
        clearTimeout(forceTimer);
        if (err) {
            logger.error({ err }, 'Error during gRPC shutdown');
        }
        try {
            await pool.end();
            logger.info('PostgreSQL pool drained');
            process.exit(0);
        } catch (poolErr) {
            logger.error({ err: poolErr }, 'Error draining PostgreSQL pool');
            process.exit(1);
        }
    });
}
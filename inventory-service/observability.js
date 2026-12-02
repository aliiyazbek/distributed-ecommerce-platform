const http = require('node:http');
const os = require('node:os');
const crypto = require('node:crypto');
const grpc = require('@grpc/grpc-js');
const pino = require('pino');
const client = require('prom-client');

const CORRELATION_HEADER = 'x-correlation-id';
const VALID_CORRELATION_ID = /^[A-Za-z0-9._-]{1,64}$/;
const statusNames = Object.fromEntries(Object.entries(grpc.status).map(([name, code]) => [code, name]));

const logger = pino({
    messageKey: 'message',
    base: { service: 'inventory-service', instance: os.hostname() },
    timestamp: () => `,"timestamp":"${new Date().toISOString()}"`,
    formatters: { level: label => ({ level: label }) },
    redact: {
        paths: ['password', 'token', 'authorization', '*.password', '*.token', '*.authorization'],
        censor: '***',
    },
});

client.collectDefaultMetrics();

const grpcDuration = new client.Histogram({
    name: 'grpc_server_handling_seconds',
    help: 'Time taken to handle a gRPC call, by method and status code',
    labelNames: ['grpc_method', 'grpc_code'],
    buckets: [0.001, 0.0025, 0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5],
});

function correlationIdOf(call) {
    const [value] = call.metadata.get(CORRELATION_HEADER);
    return typeof value === 'string' && VALID_CORRELATION_ID.test(value)
        ? value
        : crypto.randomUUID().replaceAll('-', '');
}

function instrument(method, handler) {
    return (call, callback) => {
        const log = logger.child({
            correlationId: correlationIdOf(call),
            grpcMethod: method,
            ...(call.request?.OrderId ? { orderId: call.request.OrderId } : {}),
        });
        const started = process.hrtime.bigint();
        let finished = false;

        const done = (err, response) => {
            if (finished) return;
            finished = true;

            const code = err ? statusNames[err.code] ?? 'UNKNOWN' : 'OK';
            const seconds = Number(process.hrtime.bigint() - started) / 1e9;
            grpcDuration.observe({ grpc_method: method, grpc_code: code }, seconds);

            const fields = { grpcCode: code, elapsedMs: Math.round(seconds * 1e4) / 10 };
            if (err) log.error({ ...fields, error: err.details }, `${method} failed`);
            else if (response?.Success === false) log.warn({ ...fields, result: response.Message }, `${method} rejected`);
            else log.info({ ...fields, result: response?.Message }, `${method} handled`);

            callback(err, response);
        };

        Promise.resolve()
            .then(() => handler(call, done, log))
            .catch(err => done({ code: grpc.status.INTERNAL, details: err.message }));
    };
}

function startMetricsServer(port) {
    const server = http.createServer(async (req, res) => {
        if (req.method !== 'GET' || req.url !== '/metrics') {
            res.writeHead(404).end();
            return;
        }
        try {
            const body = await client.register.metrics();
            res.writeHead(200, { 'Content-Type': client.register.contentType }).end(body);
        } catch (err) {
            logger.error({ error: err.message }, 'Could not collect metrics');
            res.writeHead(500).end();
        }
    });
    server.listen(port, () => logger.info({ port }, 'Metrics available on /metrics'));
    return server;
}

module.exports = { logger, instrument, startMetricsServer };

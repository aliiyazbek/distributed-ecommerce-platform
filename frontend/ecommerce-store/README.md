# Store frontend

React and Vite app for the e-commerce platform. It talks to the backend through the Vite proxy, so the browser only sees one origin.

## Run it

The backend runs with Docker Compose from the repository root. Follow the run guide in the root [README](../../README.md) (migrations, `docker compose up -d --build` and the test accounts), then start the store:

```sh
cd frontend/ecommerce-store
npm install
npm run dev
```

The site opens on http://localhost:5173. Vite forwards `/api`, `/images` and `/hubs` (WebSocket) to Nginx on http://localhost:5169, which spreads them over the three API instances.

New accounts are customers. `node tests/test-5/prepare.mjs`, run from the repository root, creates the admin `rt.admin@test.local` with the password `RtTest123`. To make another account an admin, set `RoleId` to `1` for that user in `users."Users"`.

## Scripts

| Command | What it does |
| --- | --- |
| `npm run dev` | Starts the dev server |
| `npm run build` | Builds for production into `dist` |
| `npm run lint` | Runs ESLint |
| `npm test` | Runs the tests in `tests` |
| `npm run test:last-piece` | Sends many orders at once for the last piece and checks that one succeeds |

## Structure

| Folder | Contents |
| --- | --- |
| `src/pages/store` | Sign in, create account, products, product details, cart, my orders |
| `src/pages/admin` | Add product, all orders |
| `src/pages/shared` | Order details, access denied and not found |
| `src/components` | Shared UI |
| `src/context` | Session and cart state |
| `src/services` | API calls and the logic around them |

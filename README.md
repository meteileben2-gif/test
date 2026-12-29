# Hello Neighbor v8 — Render Web Service

This directory is a **Render Web Service (Docker)** bundle. It runs:

- a headless Godot 4.8 authoritative server using the v8 PCK;
- a Node HTTP/WebSocket proxy on Render's assigned `PORT`;
- `GET /health` for Render health checks.

The Godot server listens on `127.0.0.1:9080`; only the proxy is public. Clients connect to:

```text
wss://YOUR-SERVICE.onrender.com/ws
```

## Create the service in Render

1. Push this `render/` directory to a Git repository Render can access.
2. In Render Dashboard choose **New > Web Service**.
3. Select the repository and choose **Docker** as the runtime.
4. Use `render/Dockerfile` (or set the repository root to `render`).
5. Choose the **Free** plan for this prototype.
6. Leave the start command as the Dockerfile's `CMD` (`bash ./start.sh`).
7. Do not override `PORT`; Render supplies it.
8. Set **Health Check Path** to `/health`.
9. Deploy and confirm the logs contain `RENDER_SERVER_READY port=9080` and the proxy listening message.

No router port forwarding is needed. The old v7 APK cannot use this service; install the signed v8 APK and choose **JOIN**, then enter the `wss://.../ws` URL.

## Local files

- `game/hello-neighbor.pck.gz` is the compressed standalone v8 server PCK, built from the signed v8 APK assets.
- `start.sh` decompresses it to `/tmp` and starts Godot with `--main-pack` and `--render-server`.
- `Dockerfile` downloads the official Godot 4.8 stable Linux binary and verifies its SHA-256 before starting the image.
- `proxy.js` forwards only `/ws` upgrades to Godot and serves `/health`.

The matching signed Android client (`versionCode 2`) is `../mp_models_build/hello_neighbor_MP_models_v8.apk` (SHA-256 `d958363e32d1648c3ee93f69a2d7fc98ba617b5037ced3d27c21c132f3235174`). It has v2/v3 signatures and the same certificate as v7.

The free Render plan can spin down after inactivity and has ephemeral storage. Expect a slow first connection and a fresh world after a restart. The bundle has been tested locally with the normal Godot binary: the server started, `/health` returned `ok`, and a v8 client connected and received a chat echo through the proxy. The minimal probe did not load the full game scene, so full-game device testing is still required. This bundle has not been deployed to Render from this conversation.

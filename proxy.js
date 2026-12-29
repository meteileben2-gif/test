const http = require('node:http');
const httpProxy = require('http-proxy');

const port = Number(process.env.PORT || 10000);
const godotPort = Number(process.env.GODOT_PORT || 9080);
const target = `ws://127.0.0.1:${godotPort}`;

const proxy = httpProxy.createProxyServer({ target, ws: true });

proxy.on('error', (err, req, res) => {
  console.error(`[proxy] ${err.message}`);
  if (res && typeof res.writeHead === 'function' && !res.headersSent) {
    res.writeHead(502);
    res.end('Bad gateway');
  } else if (res && typeof res.destroy === 'function') {
    res.destroy();
  }
});

const server = http.createServer((req, res) => {
  if (req.url === '/health') {
    res.writeHead(200, { 'Content-Type': 'text/plain' });
    res.end('ok\n');
    return;
  }
  res.writeHead(200, { 'Content-Type': 'text/plain' });
  res.end('Hello Neighbor Godot v8 server\n');
});

server.on('upgrade', (req, socket, head) => {
  if (req.url.split('?')[0] !== '/ws') {
    socket.destroy();
    return;
  }
  proxy.ws(req, socket, head, { target });
});

server.listen(port, '0.0.0.0', () => {
  console.log(`Render proxy listening on 0.0.0.0:${port}; Godot=${target}`);
});

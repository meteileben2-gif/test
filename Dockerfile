FROM node:22-bookworm-slim

RUN apt-get update && apt-get install -y --no-install-recommends \
    ca-certificates curl unzip gzip \
    libx11-6 libxcursor1 libxinerama1 libxi6 libxrandr2 libxrender1 \
    libgl1 libasound2 libpulse0 \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app

COPY package.json package-lock.json ./
RUN npm ci --omit=dev

COPY proxy.js start.sh ./
COPY game/hello-neighbor.pck.gz ./game/hello-neighbor.pck.gz

# Official Godot 4.8 stable Linux binary; checksum verified against the
# godotengine/godot-builds release asset.
RUN curl -fL --retry 3 \
      https://github.com/godotengine/godot-builds/releases/download/4.8-stable/Godot_v4.8-stable_linux.x86_64.zip \
      -o /tmp/godot.zip \
    && echo 'df6cc1aa1dab73ae61bfe9607a4cbcd8e9d8312f1c2792bc7234c2c3bb3b8893  /tmp/godot.zip' | sha256sum -c - \
    && unzip -q /tmp/godot.zip -d /app/game \
    && mv /app/game/Godot_v4.8-stable_linux.x86_64 /app/game/godot \
    && chmod +x /app/game/godot /app/start.sh \
    && rm /tmp/godot.zip

EXPOSE 10000
CMD ["bash", "./start.sh"]

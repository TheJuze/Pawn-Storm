# Deploying the web build

The game is a static site: nginx on our VPS serves the files, online play goes through Unity Multiplayer Services
(Relay over WSS), so the VPS runs no game server.

## Build

File ▸ Build Profiles ▸ **Web - Release** ▸ Build, into `build/release/`. The folder holds `index.html`, `TemplateData/`
and `Build/`, whose files are named by content hash and compressed with Brotli (`*.br`).

## Upload

```sh
rsync -av --delete build/release/ user@vps:/var/www/chanchess/
```

`--delete` removes the previous build's hashed files. A player who has the old `index.html` open keeps working until
reload only if the old files are still there; to be safe with live online games, upload without `--delete` and prune
old `Build/` files a day later.

## nginx

Brotli in browsers works only over **HTTPS** (certbot: `certbot --nginx -d <domain>`). The files are compressed
already, so nginx needs only the right headers, not the brotli module.

```nginx
server {
    listen 443 ssl http2;
    server_name <domain>;
    root /var/www/chanchess;

    # ssl_certificate ... (certbot fills these in)

    # The page: always revalidate, so a new build is picked up on reload.
    location = /index.html { add_header Cache-Control "no-cache"; }
    location /TemplateData/ { add_header Cache-Control "public, max-age=3600"; }

    # Unity's pre-compressed files. Names are content hashes, so they can be cached forever.
    # (add_header in a location replaces the outer ones, so each block repeats Cache-Control.)
    location ~ \.wasm\.br$ {
        gzip off;
        default_type application/wasm;
        add_header Content-Encoding br;
        add_header Cache-Control "public, max-age=31536000, immutable";
    }
    location ~ \.js\.br$ {
        gzip off;
        default_type application/javascript;
        add_header Content-Encoding br;
        add_header Cache-Control "public, max-age=31536000, immutable";
    }
    location ~ \.(data|symbols\.json)\.br$ {
        gzip off;
        default_type application/octet-stream;
        add_header Content-Encoding br;
        add_header Cache-Control "public, max-age=31536000, immutable";
    }
    location /Build/ { add_header Cache-Control "public, max-age=31536000, immutable"; }
}

server {
    listen 80;
    server_name <domain>;
    return 301 https://$host$request_uri;
}
```

## Check

- DevTools ▸ Network: `*.wasm.br` comes with `Content-Encoding: br` and `Content-Type: application/wasm`.
  Without them the loader stops with "Unable to parse … the file is compressed".
- Settings shows the version and build time of the build just uploaded.

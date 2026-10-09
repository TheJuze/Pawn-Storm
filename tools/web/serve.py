"""Local preview of a web build, with the headers nginx sends in production (docs/DEPLOY.md).

python -m http.server can't serve Unity's pre-compressed *.br files: they need Content-Encoding: br and the
type of the uncompressed file. Usage: python tools/web/serve.py [build/release] [port]
"""
import http.server
import os
import sys

TYPES = {".wasm": "application/wasm", ".js": "application/javascript", ".data": "application/octet-stream",
         ".json": "application/json"}


class Handler(http.server.SimpleHTTPRequestHandler):
    def guess_type(self, path):
        if path.endswith(".br") or path.endswith(".gz"):
            return TYPES.get(os.path.splitext(path[:-3])[1], "application/octet-stream")
        return super().guess_type(path)

    def end_headers(self):
        path = self.path.split("?")[0]
        if path.endswith(".br"):
            self.send_header("Content-Encoding", "br")
        elif path.endswith(".gz"):
            self.send_header("Content-Encoding", "gzip")
        self.send_header("Cache-Control", "no-cache")
        super().end_headers()


if __name__ == "__main__":
    root = sys.argv[1] if len(sys.argv) > 1 else "build/release"
    port = int(sys.argv[2]) if len(sys.argv) > 2 else 8080
    os.chdir(root)
    print(f"Serving {os.getcwd()} at http://localhost:{port}/")
    http.server.ThreadingHTTPServer(("localhost", port), Handler).serve_forever()

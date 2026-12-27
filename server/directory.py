import base64
import hashlib
import hmac
import json
import os
import re
import socketserver
import time
from http.server import BaseHTTPRequestHandler
from pathlib import Path

owner = Path("/etc/linknat/publisher.sha256").read_text().strip()
if not re.fullmatch("[0-9a-f]{64}", owner):
    raise ValueError("Missing publisher")
records = {}


class Directory(BaseHTTPRequestHandler):
    server_version = "LinkNat/0.5.0"
    sys_version = ""

    def do_GET(self):
        if self.path == "/":
            self.reply(200, b"LinkNat Directory 0.5.0\n", "text/plain")
        else:
            self.reply(404)

    def log_message(self, *args):
        pass

    def reply(self, status, data=b"", content_type="application/octet-stream"):
        self.send_response(status)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def do_POST(self):
        try:
            length = int(self.headers.get("Content-Length", "0"))
            if self.path != "/v1/endpoint" or not 0 < length <= 2048:
                return self.reply(400)
            doc = json.loads(self.rfile.read(length))
            room = doc["room"]
            if not re.fullmatch("[0-9a-f]{64}", room):
                return self.reply(400)
            now = time.monotonic()
            for key in list(records):
                if records[key][0] <= now:
                    del records[key]
            if "data" in doc:
                token = self.headers.get("Authorization", "").removeprefix("Bearer ")
                if not hmac.compare_digest(hashlib.sha256(token.encode()).hexdigest(), owner):
                    return self.reply(403)
                data = base64.b64decode(doc["data"], validate=True)
                if not 36 <= len(data) <= 128:
                    return self.reply(400)
                if room not in records and len(records) >= 128:
                    return self.reply(503)
                records[room] = (now + 90, data)
                return self.reply(204)
            if room not in records:
                return self.reply(404)
            return self.reply(200, records[room][1])
        except (TypeError, ValueError, KeyError, RecursionError):
            return self.reply(400)


path = "/run/linknat/api.sock"
Path(path).unlink(missing_ok=True)
with socketserver.UnixStreamServer(path, Directory) as server:
    os.chmod(path, 0o660)
    server.serve_forever()

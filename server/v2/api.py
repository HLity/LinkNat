import hashlib, hmac, ipaddress, json, os, re, secrets, socketserver, subprocess, time
from http.server import BaseHTTPRequestHandler
from pathlib import Path

state = Path(os.environ["STATE_DIRECTORY"]) / "room.json"
admin = (Path(os.environ["CREDENTIALS_DIRECTORY"]) / "admin").read_text().strip()
address = str(ipaddress.IPv4Address(os.environ["PUBLIC_IP"]))
room = json.loads(state.read_text()) if state.exists() else {}
live = {}
relay = None
failures = []

def save():
    tmp = state.with_suffix(".tmp")
    tmp.write_text(json.dumps(room))
    tmp.replace(state)

def digest(code):
    return hashlib.pbkdf2_hmac("sha256", code.encode(), bytes.fromhex(room["salt"]), 300000).hex()

def switch(on):
    global relay
    if relay is not None:
        relay.terminate()
        try:
            relay.wait(3)
        except subprocess.TimeoutExpired:
            relay.kill()
            relay.wait()
        relay = None
    if on:
        relay = subprocess.Popen(["./easytier-core", "--no-tun", "--private-mode", "--disable-ipv6",
            "--network-name", "LinkNat-1", "--hostname", "LinkNat-VPS", "--disable-p2p",
            "--stun-servers", "-l", "tcp://0.0.0.0:31880", "udp://0.0.0.0:31880"],
            env={"ET_NETWORK_SECRET":room["key"]}, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        time.sleep(.4)
        if relay.poll() is not None:
            raise RuntimeError("relay failed")

def endpoint(value):
    ip, port = value.split(":")
    ip = ipaddress.IPv4Address(ip)
    if not ip.is_global or ip.is_multicast or not 0 < int(port) <= 65535:
        raise ValueError()
    return f"{ip}:{int(port)}"

def request(path, data):
    now = time.monotonic()
    for node in list(live):
        if now-live[node][0] > 70:
            del live[node]
    running = relay is not None and relay.poll() is None
    if path == "/v2/admin":
        if not hmac.compare_digest(data["token"].encode(), admin.encode()):
            return 403, {}
        action = data["action"]
        if action in ("set","clear"):
            if action == "set" and not data["code"]:
                return 400, {}
            switch(False)
            live.clear()
            room.clear()
            failures.clear()
            if action == "set":
                room.update(salt=secrets.token_hex(16), key=secrets.token_hex(32).upper(), ids={})
                room["hash"] = digest(data["code"])
            save()
        elif action in ("on","off") and room:
            switch(action == "on")
            room["relay"] = action == "on"
            save()
        elif action != "status":
            return 400, {}
        return 200, dict(version="1.1.0", enabled=bool(room), count=len(live), relay=relay is not None and relay.poll() is None)
    if path != "/v2/sync":
        return 404, {}
    failures[:] = [x for x in failures if now-x < 60]
    if len(failures) >= 15:
        return 429, {}
    if not room or not hmac.compare_digest(room["hash"], digest(data["code"])):
        failures.append(now)
        return 403, {}
    node = data["node"]
    if not re.fullmatch("[0-9a-f]{32}",node):
        return 400, {}
    urls = [proto+"://"+endpoint(data[proto]) for proto in ("tcp","udp") if data.get(proto)]
    if node not in room["ids"]:
        if len(room["ids"]) >= 254:
            return 409, {}
        room["ids"][node] = len(room["ids"])+1
        save()
    live[node] = (now,urls)
    peers = [url for other,(_,items) in live.items() if other != node for url in items]
    if running:
        peers += [f"{proto}://{address}:31880" for proto in ("tcp","udp")]
    return 200, dict(key=room["key"], id=room["ids"][node], peers=peers, relay=running)

class Handler(BaseHTTPRequestHandler):
    def log_message(self,*args):
        pass
    def reply(self,status,body,mime="application/json"):
        self.send_response(status)
        self.send_header("Content-Type",mime+"; charset=utf-8")
        self.send_header("Content-Length",str(len(body)))
        self.send_header("Content-Security-Policy","default-src 'self'; frame-ancestors 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; base-uri 'none'")
        self.end_headers()
        self.wfile.write(body)
    def do_GET(self):
        if self.path == "/admin":
            self.reply(200,Path("admin.html").read_bytes(),"text/html")
        else:
            self.reply(404,b"{}")
    def do_POST(self):
        try:
            size = int(self.headers.get("Content-Length",0))
            if not 0 < size <= 65536 or self.headers.get_content_type() != "application/json":
                raise ValueError()
            status, data = request(self.path,json.loads(self.rfile.read(size)))
        except (ValueError, KeyError, AttributeError, TypeError, RecursionError):
            status, data = 400, {}
        except Exception:
            status, data = 500, {}
        self.reply(status,json.dumps(data).encode())

if __name__ == "__main__":
    if room.get("relay"):
        switch(True)
    sock = Path(os.environ["RUNTIME_DIRECTORY"])/"api.sock"
    sock.unlink(missing_ok=True)
    with socketserver.UnixStreamServer(str(sock), Handler) as server:
        sock.chmod(0o660)
        server.serve_forever()

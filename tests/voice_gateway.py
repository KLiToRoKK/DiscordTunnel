"""Live opt-in test. Uses the last Discord voice hosts, no account credentials or channel join."""
import base64
import hashlib
import json
import os
import re
import socket
import ssl
import struct
import subprocess
import sys
from pathlib import Path
from urllib.parse import urlsplit

from loopback import free_port, run_box


def voice_hello(listener, hostname, original_port, http=False):
    # Simulate an IP cached by Discord on another network. The upstream rejects requests
    # addressed to this IP: it must receive the original hostname from the client.
    addr = "198.18.4.250"
    with socket.create_connection(("127.0.0.1", listener), 6) as conn:
        with conn.makefile("rb") as reader:
            if http:
                dest = f"{hostname}:{original_port}"
                conn.sendall(f"CONNECT {dest} HTTP/1.1\r\nHost: {dest}\r\n\r\n".encode())
                assert reader.readline(2048).split()[1] == b"200"
                while reader.readline(2048) not in (b"\r\n", b""):
                    pass
            else:
                conn.sendall(b"\x05\x01\x00")
                assert reader.read(2) == b"\x05\x00"
                conn.sendall(b"\x05\x01\x00\x01" + socket.inet_aton(addr) + struct.pack("!H", original_port))
                header = reader.read(4)
                assert header[:2] == b"\x05\x00", header
                reader.read({1: 4, 4: 16}[header[3]] + 2)
        with ssl.create_default_context().wrap_socket(conn, server_hostname=hostname) as tls:
            key = base64.b64encode(os.urandom(16)).decode()
            tls.sendall((f"GET /?v=8 HTTP/1.1\r\nHost: {hostname}:{original_port}\r\n"
                         "Connection: Upgrade\r\nUpgrade: websocket\r\nSec-WebSocket-Version: 13\r\n"
                         f"Sec-WebSocket-Key: {key}\r\n\r\n").encode())
            with tls.makefile("rb") as wire:
                assert wire.readline(2048).split()[1] == b"101"
                headers = {}
                while True:
                    line = wire.readline(4096)
                    if line == b"\r\n":
                        break
                    name, value = line.split(b":", 1)
                    headers[name.lower()] = value.strip()
                digest = hashlib.sha1((key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11").encode()).digest()
                assert headers[b"sec-websocket-accept"] == base64.b64encode(digest)
                first, length = wire.read(2)
                assert first == 0x81 and length < 127
                if length == 126:
                    length, = struct.unpack("!H", wire.read(2))
                assert length <= 8192 and json.loads(wire.read(length))["op"] == 8
    return addr


def test():
    log = Path(os.environ["APPDATA"]) / "discord/logs/discord-webrtc_0"
    peers = set()
    for url in re.findall(r"wss://[^\s,]+", log.read_text(encoding="utf8", errors="replace")):
        uri = urlsplit(url)
        if uri.hostname and uri.hostname.endswith(".discord.media") and (uri.port or 443) in (443, 2053, 2083, 2087, 2096, 8443):
            peers.add((uri.hostname, uri.port or 443))
    assert peers, "No recent voice gateway to test"
    proxy_port = free_port(socket.SOCK_STREAM)
    uid = "22e9394c-f675-4be3-a61a-8656bc5ac33e"
    proxy = dict(type="vless", listen="127.0.0.1", listen_port=proxy_port, users=[dict(uuid=uid)])
    link = f"vless://{uid}@127.0.0.1:{proxy_port}?type=tcp\n".encode()
    server = dict(inbounds=[proxy], outbounds=[dict(type="direct", tag="public")],
                  dns=dict(servers=[dict(type="https", tag="remote-dns", server="1.1.1.1")]),
                  route=dict(default_domain_resolver="remote-dns", rules=[
                      dict(domain=[host for host, _ in peers], action="route", outbound="public"),
                      dict(action="reject")]))
    with run_box(server) as server_log:
        listener = free_port(socket.SOCK_STREAM)
        client = json.loads(subprocess.check_output([sys.argv[1], "--http", str(listener)], input=link))
        client["inbounds"] = [i for i in client["inbounds"] if i["type"] == "http"]
        with run_box(client):
            for hostname, port in sorted(peers):
                start = len(server_log)
                voice_hello(listener, hostname, port, http=True)
                assert any(f"connection to {hostname}:{port}" in line for line in server_log[start:])
                print("HTTP CONNECT with no gateway history: authenticated TLS and Voice Hello OK")
        for original in [False, True]:
            cmd = [sys.argv[1]] + (["--original-voice-port"] if original else [])
            client = json.loads(subprocess.check_output(cmd, input=link))
            listener = free_port(socket.SOCK_STREAM)
            client["inbounds"] = [dict(type="socks", listen="127.0.0.1", listen_port=listener)]
            # The test driver takes the place of the GUI's probe process.
            for rule in client["route"]["rules"]:
                for item in [rule] + [leaf for group in rule.get("rules", []) for leaf in group.get("rules", [])]:
                    if "process_path" in item:
                        item["process_path"] = sys.executable
            with run_box(client):
                for hostname, port in sorted(peers):
                    start = len(server_log)
                    voice_hello(listener, hostname, port)
                    expected = port if original else 443
                    assert any(f"connection to {hostname}:{expected}" in line for line in server_log[start:]), "Wrong proxy destination"
                    print(f"Voice Hello through VLESS, requested {port}, observed {expected}")


if __name__ == "__main__":
    test()

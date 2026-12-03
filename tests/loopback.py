"""Run local TCP and UDP echo through real proxies using the Check.exe config emitter."""
import contextlib
import json
import os
import re
import socket
import subprocess
import sys
import threading
from pathlib import Path

core = Path(__file__).resolve().parents[1] / "portable/engine/sing-box.exe"
emitter = sys.argv[1]
host = "127.0.0.1"


def free_port(socktype):
    with socket.socket(type=socktype) as sock:
        sock.bind((host, 0))
        return sock.getsockname()[1]


@contextlib.contextmanager
def run_box(config):
    with subprocess.Popen(
        [str(core), "run", "-c", "stdin", "--disable-color"],
        stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
        creationflags=subprocess.CREATE_NO_WINDOW,
    ) as child:
        try:
            child.stdin.write(json.dumps(config).encode())
            child.stdin.close()
            ready = threading.Event()
            lines = []

            def drain():
                for line in child.stdout:
                    lines.append(line.decode(errors="replace"))
                    if b"sing-box started" in line:
                        ready.set()
                ready.set()

            reader = threading.Thread(target=drain, daemon=True)
            reader.start()
            if not ready.wait(8) or child.poll() is not None:
                raise RuntimeError("".join(lines[-10:]))
            yield lines
        finally:
            child.terminate()
            child.wait(5)


def echo_tcp(listener):
    conn, _ = listener.accept()
    with conn:
        conn.sendall(conn.recv(1024))


def echo_udp(listener):
    data, addr = listener.recvfrom(2048)
    listener.sendto(data, addr)


def test(protocol, cert, key, encoding=None):
    port = free_port(socket.SOCK_STREAM if protocol == "vless" else socket.SOCK_DGRAM)
    entrance = free_port(socket.SOCK_STREAM)
    inbound = dict(type=protocol, listen=host, listen_port=port)
    if protocol == "vless":
        uid = "22e9394c-f675-4be3-a61a-8656bc5ac33e"
        inbound.update(users=[dict(uuid=uid)])
        link = f"vless://{uid}@localhost:{port}?type=tcp"
        if encoding == "auto":
            inbound.update(tls=dict(enabled=True, certificate=cert, key=key))
            link += "&security=tls&insecure=true"
        if encoding is not None:
            link += "&packetEncoding=" + encoding
    else:
        inbound.update(tls=dict(enabled=True, certificate=cert, key=key))
        if protocol == "hysteria":
            inbound.update(up_mbps=25, down_mbps=25, users=[dict(auth_str="localtest")])
            link = f"hysteria://{host}:{port}?auth=localtest&upmbps=25&downmbps=25&insecure=1"
        else:
            inbound.update(users=[dict(password="localtest")])
            inbound.update(obfs=dict(type="salamander", password="test/obfs"))
            link = f"hy2://localtest@localhost:{port}/?security=tls&obfs-password=test%2Fobfs&allowInsecure=1#local"

    client = json.loads(subprocess.check_output([emitter], input=(link + "\n").encode()))
    if protocol == "vless":
        expected = {None: "xudp", "auto": "xudp", "XUDP": "xudp", "packet": "packetaddr",
                    "packetaddr": "packetaddr", "none": "", "": ""}
        assert client["outbounds"][0]["packet_encoding"] == expected[encoding]
    assert client["route"]["final"] == "direct"
    tun = client["inbounds"][0]
    assert tun["auto_route"] and not tun["strict_route"] and tun["dns_mode"] == "native"
    assert tun["address"][0] == "172.29.251.1/30"
    client["inbounds"] = [dict(type="direct", listen=host, listen_port=entrance)]
    payload = os.urandom(32)
    with socket.socket() as tcp, socket.socket(type=socket.SOCK_DGRAM) as udp:
        tcp.bind((host, 0))
        tcp.listen(1)
        dest = tcp.getsockname()[1]
        udp.bind((host, dest))
        for func, sock in [(echo_tcp, tcp), (echo_udp, udp)]:
            threading.Thread(target=func, args=(sock,), daemon=True).start()
        client["route"] = dict(default_domain_resolver="regular-dns", rules=[dict(action="route", outbound="proxy",
                                         override_address=host, override_port=dest)])
        client["dns"] = dict(servers=[client["dns"]["servers"][0]])
        with run_box(dict(inbounds=[inbound])), run_box(client):
            with socket.create_connection((host, entrance), 6) as probe:
                probe.sendall(payload)
                assert probe.makefile("rb").read(len(payload)) == payload
            with socket.socket(type=socket.SOCK_DGRAM) as probe:
                probe.settimeout(6)
                probe.sendto(payload, (host, entrance))
                assert probe.recv(1024) == payload
    print(f"{protocol} {encoding!r}: TCP and UDP loopback echo OK")


if __name__ == "__main__":
    pem = subprocess.check_output([str(core), "generate", "tls-keypair", "localhost"],
                                  stderr=subprocess.STDOUT).decode()
    cert = re.search(r"-----BEGIN CERTIFICATE-----.*?-----END CERTIFICATE-----", pem, re.S).group()
    key = re.search(r"-----BEGIN [A-Z ]*PRIVATE KEY-----.*?-----END [A-Z ]*PRIVATE KEY-----", pem, re.S).group()
    for encoding in [None, "auto", "XUDP", "packet", "packetaddr", "none", ""]:
        test("vless", cert, key, encoding)
    for name in ["hysteria2", "hysteria"]:
        test(name, cert, key)

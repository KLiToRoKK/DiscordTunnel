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


def test(protocol, cert, key, encoding=None, full=False):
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

    client = json.loads(subprocess.check_output([emitter] + (["--full"] if full else []), input=(link + "\n").encode()))
    if protocol == "vless":
        expected = {None: "xudp", "auto": "xudp", "XUDP": "xudp", "packet": "packetaddr",
                    "packetaddr": "packetaddr", "none": "", "": ""}
        assert client["outbounds"][0]["packet_encoding"] == expected[encoding]
    assert client["route"]["final"] == ("proxy" if full else "direct")
    tun = client["inbounds"][0]
    assert tun["auto_route"] and tun["strict_route"] == full
    assert tun["dns_mode"] == ("hijack" if full else "native")
    assert tun["address"][0] == "172.29.251.1/30"
    # Keep the test proxy local even if another TUN intercepts the host's DNS.
    # Preserve the domain in the outbound to exercise hostname resolution.
    assert client["dns"]["servers"][0]["tag"] == "regular-dns"
    client["dns"]["servers"][0] = dict(type="hosts", tag="regular-dns",
                                       predefined={"localhost": host})
    client["inbounds"] = [dict(type="direct", listen=host, listen_port=entrance)]
    payload = os.urandom(32)
    with socket.socket() as tcp, socket.socket(type=socket.SOCK_DGRAM) as udp:
        tcp.bind((host, 0))
        tcp.listen(1)
        dest = tcp.getsockname()[1]
        udp.bind((host, dest))
        for func, sock in [(echo_tcp, tcp), (echo_udp, udp)]:
            threading.Thread(target=func, args=(sock,), daemon=True).start()
        if full:
            # Replace only the Windows adapter. Keep the application's route and DNS policy.
            client["inbounds"][0].update(override_address=host, override_port=dest)
        else:
            client["route"] = dict(default_domain_resolver="regular-dns", rules=[dict(action="route", outbound="proxy",
                                             override_address=host, override_port=dest)])
            client["dns"] = dict(servers=[client["dns"]["servers"][0]])
        with run_box(dict(inbounds=[inbound])), run_box(client) as logs:
            with socket.create_connection((host, entrance), 6) as probe:
                probe.sendall(payload)
                assert probe.makefile("rb").read(len(payload)) == payload
            with socket.socket(type=socket.SOCK_DGRAM) as probe:
                probe.settimeout(6)
                probe.sendto(payload, (host, entrance))
                assert probe.recv(1024) == payload
            if full:
                assert any("[proxy]: outbound connection to" in line for line in logs)
                assert any("[proxy]: outbound packet connection to" in line for line in logs)
                assert not any("[direct]: outbound" in line for line in logs)
    print(f"{protocol} {encoding!r} full={full}: TCP and UDP loopback echo OK")


def test_browser_dns():
    # An unlisted process stands in for the shared Windows DNS Client.
    link = b"vless://22e9394c-f675-4be3-a61a-8656bc5ac33e@127.0.0.1:443\n"
    for app in ("Chrome", "Edge", "Codex", "Antigravity"):
        config = json.loads(subprocess.check_output([emitter, "--app", app], input=link))
        browser = app in ("Chrome", "Edge")
        tun = config["inbounds"][0]
        assert tun["strict_route"] == browser
        assert tun["dns_mode"] == ("hijack" if browser else "native")
        assert config["route"]["final"] == "direct"
        assert config["dns"]["final"] == ("discord-dns" if browser else "regular-dns")
        if not browser:
            continue
        remote = config["dns"]["servers"][-1]
        assert remote["type"] == "https" and remote["detour"] == "proxy"
        for idx, tag in [(0, "regular-dns"), (-1, "discord-dns")]:
            answer = "192.0.2.12" if idx == -1 else "192.0.2.99"
            config["dns"]["servers"][idx] = dict(type="hosts", tag=tag, predefined={"dual.test": answer})
        port = free_port(socket.SOCK_STREAM)
        config["inbounds"] = [dict(type="direct", listen=host, listen_port=port,
                                   override_address="192.0.2.1", override_port=53)]
        query = bytes.fromhex("123401000001000000000000") + b"\x04dual\x04test\0\0\1\0\1"
        with run_box(config), socket.socket(type=socket.SOCK_DGRAM) as udp:
            udp.settimeout(4)
            udp.sendto(query, (host, port))
            assert udp.recv(1024).endswith(socket.inet_aton("192.0.2.12"))
            with socket.create_connection((host, port), 4) as tcp:
                tcp.sendall(len(query).to_bytes(2, "big") + query)
                with tcp.makefile("rb") as stream:
                    size = int.from_bytes(stream.read(2), "big")
                    assert stream.read(size).endswith(socket.inet_aton("192.0.2.12"))
        print(app, "shared DNS over UDP/TCP OK")


def test_dns_fallback():
    # The upstream always has both records. Only the fallback should suppress AAAA.
    link = b"vless://22e9394c-f675-4be3-a61a-8656bc5ac33e@127.0.0.1:443\n"
    for mode in ["--full", "--full4"]:
        config = json.loads(subprocess.check_output([emitter, mode], input=link))
        port = free_port(socket.SOCK_DGRAM)
        config["inbounds"] = [dict(type="direct", network="udp", listen=host,
                                   listen_port=port, override_address="192.0.2.1", override_port=53)]
        config["dns"]["servers"][-1] = dict(type="hosts", tag="discord-dns",
            predefined={"dual.test": ["192.0.2.12", "2001:db8::12"]})
        with run_box(config), socket.socket(type=socket.SOCK_DGRAM) as probe:
            probe.settimeout(3)
            for kind in (1, 28):
                query = bytes.fromhex("123401000001000000000000") + b"\x04dual\x04test\0" + bytes([0, kind, 0, 1])
                probe.sendto(query, (host, port))
                reply = probe.recv(1024)
                assert reply[:2] == query[:2] and reply[3] & 15 == 0
                assert int.from_bytes(reply[6:8], "big") == (0 if mode == "--full4" and kind == 28 else 1)
    print("Dual-stack DNS and IPv4-only fallback OK")


if __name__ == "__main__":
    test_browser_dns()
    test_dns_fallback()
    pem = subprocess.check_output([str(core), "generate", "tls-keypair", "localhost"],
                                  stderr=subprocess.STDOUT).decode()
    cert = re.search(r"-----BEGIN CERTIFICATE-----.*?-----END CERTIFICATE-----", pem, re.S).group()
    key = re.search(r"-----BEGIN [A-Z ]*PRIVATE KEY-----.*?-----END [A-Z ]*PRIVATE KEY-----", pem, re.S).group()
    for encoding in [None, "auto", "XUDP", "packet", "packetaddr", "none", ""]:
        test("vless", cert, key, encoding)
    for name in ["hysteria2", "hysteria"]:
        test(name, cert, key)
    for name in ["vless", "hysteria2", "hysteria"]:
        test(name, cert, key, full=True)

#!/usr/bin/env python3
"""example local-protocol client: python3 client.py next
protocol: docs/local-protocol.md (json lines, 127.0.0.1:47831)"""
import json, socket, sys
cmd = sys.argv[1] if len(sys.argv) > 1 else "toggle"
args = json.loads(sys.argv[2]) if len(sys.argv) > 2 else {}
with socket.create_connection(("127.0.0.1", 47831), timeout=2) as s:
    s.sendall((json.dumps({"cmd": cmd, "args": args}) + "\n").encode())
    print(s.recv(4096).decode().strip())

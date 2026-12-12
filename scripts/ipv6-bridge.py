#!/usr/bin/env python3
"""Lightweight Mac IPv4->IPv6 TCP bridge so Docker containers can reach pure-IPv6 upstream VPS via host.docker.internal."""
import asyncio
import os
import socket
import sys

LISTEN_HOST = os.environ.get("IPV6_BRIDGE_HOST", "127.0.0.1")
LISTEN_PORT = int(os.environ.get("IPV6_BRIDGE_PORT", "14380"))
TARGET_HOST = os.environ.get("IPV6_BRIDGE_TARGET_HOST", "2600:1900:4040:6863::")
TARGET_PORT = int(os.environ.get("IPV6_BRIDGE_TARGET_PORT", "44380"))


async def pipe(r: asyncio.StreamReader, w: asyncio.StreamWriter):
    try:
        while True:
            chunk = await r.read(65536)
            if not chunk:
                break
            w.write(chunk)
            await w.drain()
    except Exception:
        pass
    finally:
        try:
            if w.can_write_eof():
                w.write_eof()
        except Exception:
            pass


async def handle(cr: asyncio.StreamReader, cw: asyncio.StreamWriter):
    try:
        ur, uw = await asyncio.wait_for(
            asyncio.open_connection(TARGET_HOST, TARGET_PORT), 15
        )
    except Exception:
        try:
            cw.close()
        except Exception:
            pass
        return
    t1 = asyncio.create_task(pipe(cr, uw))
    t2 = asyncio.create_task(pipe(ur, cw))
    await asyncio.wait([t1, t2], return_when=asyncio.ALL_COMPLETED)
    for w in (uw, cw):
        try:
            w.close()
        except Exception:
            pass


async def main():
    srv = await asyncio.start_server(handle, host=LISTEN_HOST, port=LISTEN_PORT, reuse_address=True)
    print(f"[ipv6-bridge] listening on {LISTEN_HOST}:{LISTEN_PORT} -> [{TARGET_HOST}]:{TARGET_PORT}", flush=True)
    async with srv:
        await srv.serve_forever()


if __name__ == "__main__":
    try:
        asyncio.run(main())
    except KeyboardInterrupt:
        sys.exit(0)

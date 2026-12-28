"""Serves this folder on 127.0.0.1 only, for the web check. Python's own http.server looks up the Mac's name first,
which makes macOS ask about the local network: that question covers the browser, and the page waits for its answer."""
import functools
import http.server
import pathlib
import socketserver
import sys


class Server(socketserver.ThreadingTCPServer):
    allow_reuse_address = True
    daemon_threads = True


handler = functools.partial(http.server.SimpleHTTPRequestHandler, directory=str(pathlib.Path(__file__).parent))
with Server(("127.0.0.1", int(sys.argv[1])), handler) as server:
    server.serve_forever()

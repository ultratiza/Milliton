#!/usr/bin/env python3
"""
Milliton Launcher
- Modo App de Escritorio (por defecto): abre Milliton como ventana independiente (pywebview o Edge/Chrome --app).
- Modo Navegador (--browser): abre Milliton en el navegador predeterminado.
"""

import argparse
import functools
import http.server
import os
import shutil
import socketserver
import subprocess
import sys
import tempfile
import threading
import webbrowser
from pathlib import Path

APP_DIR = Path(__file__).resolve().parent


class QuietHandler(http.server.SimpleHTTPRequestHandler):
    def log_message(self, format, *args):
        pass

    def end_headers(self):
        self.send_header("Cache-Control", "no-store")
        super().end_headers()


def start_server():
    handler = functools.partial(QuietHandler, directory=str(APP_DIR))
    socketserver.TCPServer.allow_reuse_address = True
    try:
        httpd = socketserver.TCPServer(("127.0.0.1", 47291), handler)
    except OSError:
        httpd = socketserver.TCPServer(("127.0.0.1", 0), handler)
    port = httpd.server_address[1]
    thread = threading.Thread(target=httpd.serve_forever, daemon=True)
    thread.start()
    return httpd, port


def find_chromium_browser():
    candidates = [
        shutil.which("msedge"),
        shutil.which("chrome"),
        r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
        r"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
        r"C:\Program Files\Google\Chrome\Application\chrome.exe",
        r"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
        os.path.expandvars(r"%LOCALAPPDATA%\Google\Chrome\Application\chrome.exe"),
    ]
    for c in candidates:
        if c and os.path.isfile(c):
            return c
    return None


def main():
    parser = argparse.ArgumentParser(description="Lanzador de Milliton (App de escritorio o Navegador)")
    parser.add_argument("--browser", action="store_true", help="Abrir en el navegador predeterminado")
    args = parser.parse_args()

    httpd, port = start_server()
    url = f"http://127.0.0.1:{port}/index.html"

    if args.browser:
        print(f"Milliton corriendo en {url} (Ctrl+C para cerrar)")
        webbrowser.open(url)
        try:
            threading.Event().wait()
        except KeyboardInterrupt:
            httpd.shutdown()
        return

    # 1. Try native pywebview if installed
    try:
        import webview  # type: ignore

        webview.create_window("Milliton", url, width=1440, height=900, min_size=(960, 600))
        webview.start()
        httpd.shutdown()
        return
    except ImportError:
        pass

    # 2. Standalone Chromium/Edge App Window (no tabs, no address bar)
    browser_exe = find_chromium_browser()
    if browser_exe:
        profile_dir = Path(tempfile.gettempdir()) / "milliton_app_profile"
        profile_dir.mkdir(parents=True, exist_ok=True)
        proc = subprocess.Popen(
            [
                browser_exe,
                f"--app={url}",
                f"--user-data-dir={profile_dir}",
                "--window-size=1440,900",
                "--no-first-run",
                "--no-default-browser-check",
            ]
        )
        proc.wait()
        httpd.shutdown()
        return

    # 3. Fallback to default browser
    print(f"Milliton corriendo en {url} (Ctrl+C para cerrar)")
    webbrowser.open(url)
    try:
        threading.Event().wait()
    except KeyboardInterrupt:
        httpd.shutdown()


if __name__ == "__main__":
    main()

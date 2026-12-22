"""A minimal MCP client: stdio, one JSON message per line."""
import json
import os
import queue
import subprocess
import threading
import time

NO_WINDOW = 0x08000000


class Client:
    def __init__(self, command, env=None, log=None):
        self.process = subprocess.Popen(
            command, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=open(log, "ab") if log else subprocess.DEVNULL,
            env={**os.environ, **(env or {})}, creationflags=NO_WINDOW)
        self.answers = queue.Queue()
        self.last = 0
        threading.Thread(target=self._read, daemon=True).start()
        self.request("initialize", {"protocolVersion": "2025-06-18", "capabilities": {},
                                    "clientInfo": {"name": "bench", "version": "1"}})
        self._write({"jsonrpc": "2.0", "method": "notifications/initialized"})

    def _read(self):
        for line in self.process.stdout:
            with_json = line.strip().startswith(b"{")
            if with_json:
                self.answers.put(json.loads(line))
        self.answers.put(None)

    def _write(self, message):
        self.process.stdin.write((json.dumps(message) + "\n").encode())
        self.process.stdin.flush()

    def request(self, method, params, timeout=60):
        self.last += 1
        wanted = self.last
        self._write({"jsonrpc": "2.0", "id": wanted, "method": method, "params": params})
        end = time.time() + timeout
        while True:
            message = self.answers.get(timeout=max(0.1, end - time.time()))
            if message is None:
                raise OSError("server stopped")
            if message.get("id") == wanted and "method" not in message:
                return message

    def call(self, name, **arguments):
        """(is an error, text)"""
        answer = self.request("tools/call", {"name": name, "arguments": arguments})
        if "error" in answer:
            return True, answer["error"].get("message", "")
        result = answer["result"]
        return bool(result.get("isError")), "\n".join(c.get("text", "<image>") for c in result.get("content", []))

    def close(self):
        try:
            self.process.stdin.close()
            self.process.wait(5)
        except (OSError, subprocess.TimeoutExpired):
            pass
        subprocess.run(["taskkill", "/F", "/T", "/PID", str(self.process.pid)], capture_output=True, creationflags=NO_WINDOW)

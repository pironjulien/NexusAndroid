"""mobilerun's own local driver (AndroidDriver and its Portal app), served over stdio like the two others."""
import asyncio
import json
import os
import sys

from mobilerun_core_local.driver.android.adb import AndroidDriver


async def main():
    driver = AndroidDriver(os.environ["SERIAL"])
    await driver.connect()
    loop = asyncio.get_running_loop()
    while line := await loop.run_in_executor(None, sys.stdin.readline):
        message = json.loads(line)
        if "id" not in message:
            continue
        result = {}
        if message["method"] == "tools/call":
            call = message["params"]
            try:
                value = await getattr(driver, call["name"])(**call["arguments"])
                result = {"content": [{"type": "text", "text": value if isinstance(value, str) else json.dumps(value)}]}
            except Exception as error:
                result = {"isError": True, "content": [{"type": "text", "text": repr(error)}]}
        sys.stdout.write(json.dumps({"jsonrpc": "2.0", "id": message["id"], "result": result}) + "\n")
        sys.stdout.flush()


asyncio.run(main())

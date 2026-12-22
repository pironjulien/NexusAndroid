"""AndroidWorld as it is, except for what Windows and a shared PC require: an adb server of its own (AndroidWorld restarts
the server it uses, which would cut a real phone) and temporary files that another program can open."""
import contextlib
import os
import sys
import tempfile
import time
import types

BENCH = os.environ["BENCH"]
sys.path.insert(0, os.path.join(BENCH, "repo"))
ENV = dict(os.environ)
PORT = int(ENV["ANDROID_ADB_SERVER_PORT"])
assert PORT != 5037, "this bench never uses the PC's own adb server"

from android_env.components import adb_call_parser, adb_controller, config_classes  # noqa: E402

_config = config_classes.AdbControllerConfig.__init__
_controller = adb_controller.AdbController.__init__


def _with_port(self, *args, **options):
    options.setdefault("adb_server_port", PORT)
    _config(self, *args, **options)


def _with_environment(self, config):
    _controller(self, config)
    os.environ.update(ENV)
    self._os_env_vars = dict(ENV)


@contextlib.contextmanager
def _temporary(delete=True, **options):
    file = tempfile.NamedTemporaryFile(delete=False, **options)
    write = file.write
    file.write = lambda data: (write(data), file.flush())[0]
    try:
        yield file
    finally:
        file.close()
        if delete:
            os.unlink(file.name)


config_classes.AdbControllerConfig.__init__ = _with_port
adb_controller.AdbController.__init__ = _with_environment
adb_controller.AdbController._restart_server = lambda self, timeout=None: time.sleep(1)
adb_call_parser.tempfile = types.SimpleNamespace(NamedTemporaryFile=_temporary)

from android_world.env import env_launcher  # noqa: E402


def load(setup=False):
    return env_launcher.load_and_setup_env(
        console_port=int(ENV["SERIAL"].split("-")[1]), emulator_setup=setup, adb_path=ENV["ADB"], grpc_port=8600)


if __name__ == "__main__":  # python world.py: installs AndroidWorld's apps once
    load(setup=True).close()

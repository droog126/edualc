"""验证输入法接口直接控制 fcitx5，并沿用本地来源与显示编号限制。"""

import importlib.util
import json
import threading
import unittest
from http.client import HTTPConnection
from pathlib import Path
from unittest.mock import patch


spec = importlib.util.spec_from_file_location(
    "clipboard_bridge", Path(__file__).with_name("clipboard-bridge.py")
)
bridge = importlib.util.module_from_spec(spec)
spec.loader.exec_module(bridge)


class InputMethodTest(unittest.TestCase):
    def request(self, method, path, headers=None):
        server = bridge.ThreadingHTTPServer(("127.0.0.1", 0), bridge.Handler)
        thread = threading.Thread(target=server.serve_forever, daemon=True)
        thread.start()
        conn = HTTPConnection("127.0.0.1", server.server_port, timeout=2)
        try:
            conn.request(method, path, headers=headers or {})
            response = conn.getresponse()
            return response.status, response.read()
        finally:
            conn.close()
            server.shutdown()
            server.server_close()
            thread.join()

    def test_native_toggle_returns_confirmed_state(self):
        outputs = iter(["1", "", "2", "pinyin"])

        def run(args, **kwargs):
            self.assertEqual(kwargs["env"]["DISPLAY"], ":78")
            return bridge.subprocess.CompletedProcess(args, 0, next(outputs).encode())

        with patch.object(bridge.subprocess, "run", side_effect=run) as command:
            result = bridge.input_method("78", toggle=True)
        self.assertEqual(result, {"active": True, "name": "pinyin"})
        self.assertEqual(command.call_args_list[1].args[0], ["/usr/bin/fcitx5-remote", "-t"])

    def test_unavailable_input_method_is_not_reported_as_english(self):
        with patch.object(
            bridge.subprocess, "run",
            return_value=bridge.subprocess.CompletedProcess([], 0, b"0"),
        ):
            with self.assertRaisesRegex(RuntimeError, "未运行"):
                bridge.input_method("78", toggle=True)

    def test_input_method_routes_never_transfer_clipboard(self):
        with (
            patch.object(bridge, "input_method", return_value={"active": True, "name": "pinyin"}) as control,
            patch.object(bridge, "set_clipboard") as write_clipboard,
            patch.object(bridge, "get_clipboard") as read_clipboard,
        ):
            status, data = self.request("GET", "/?action=input-method&display=79")
            self.assertEqual(status, 200)
            self.assertEqual(json.loads(data)["name"], "pinyin")
            control.assert_called_with("79", False)
            status, _ = self.request(
                "POST", "/?action=input-method&display=78",
                {"Origin": "http://127.0.0.1:8317"},
            )
            self.assertEqual(status, 200)
            control.assert_called_with("78", True)
            write_clipboard.assert_not_called()
            read_clipboard.assert_not_called()

    def test_other_origins_cannot_toggle(self):
        with patch.object(bridge, "input_method") as control:
            status, _ = self.request(
                "POST", "/?action=input-method", {"Origin": "https://example.com"}
            )
            self.assertEqual(status, 403)
            control.assert_not_called()

    def test_invalid_display_cannot_toggle(self):
        with patch.object(bridge, "input_method") as control:
            status, _ = self.request("POST", "/?action=input-method&display=80")
            self.assertEqual(status, 400)
            control.assert_not_called()


if __name__ == "__main__":
    unittest.main()

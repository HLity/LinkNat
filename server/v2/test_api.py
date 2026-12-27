import importlib
import os
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch


class DirectoryTest(unittest.TestCase):
    def test_room(self):
        with tempfile.TemporaryDirectory() as tmp, patch.dict(os.environ, {
            "STATE_DIRECTORY":tmp, "CREDENTIALS_DIRECTORY":tmp, "PUBLIC_IP":"192.0.2.1"
        }):
            Path(tmp,"admin").write_text("test-only")
            api = importlib.import_module("api")
            def admin(action,code=""):
                return api.request("/v2/admin",dict(action=action,code=code,token="test-only"))
            def sync(node,code="测试 !",**fields):
                return api.request("/v2/sync",dict(node=node*32,code=code,**fields))
            self.assertEqual(api.request("/v2/admin",dict(token="bad"))[0],403)
            self.assertEqual(admin("set","测试 !")[0],200)
            self.assertEqual(sync("a","bad")[0],403)
            with self.assertRaises(ValueError):
                sync("a",udp="127.0.0.1:1234")
            a=sync("a",tcp="1.1.1.1:1234",udp="1.1.1.1:1235")[1]
            b=sync("b")[1]
            self.assertEqual(a["key"],b["key"])
            self.assertNotEqual(a["id"],b["id"])
            self.assertEqual(b["peers"],["tcp://1.1.1.1:1234","udp://1.1.1.1:1235"])
            self.assertEqual(sync("a")[1]["id"],a["id"])
            with patch.object(api.subprocess,"Popen") as proc:
                proc.return_value.poll.return_value=None
                self.assertTrue(admin("on")[1]["relay"])
                self.assertEqual(len(sync("b")[1]["peers"]),2)
                self.assertFalse(admin("off")[1]["relay"])
                proc.return_value.terminate.assert_called_once()
            admin("set","new")
            self.assertEqual(sync("a")[0],403)
            self.assertNotEqual(sync("a","new")[1]["key"],a["key"])
            self.assertFalse(admin("clear")[1]["enabled"])
            self.assertEqual(sync("a","new")[0],403)

if __name__=="__main__":
    unittest.main()

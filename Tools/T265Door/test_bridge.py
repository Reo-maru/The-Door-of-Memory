import json
import math
import socket
import subprocess
import sys
import unittest
from pathlib import Path
from t265_bridge import encode_pose


class BridgeTests(unittest.TestCase):
    def test_packet_contract_and_invalid_rotation(self):
        value = json.loads(encode_pose('test-session', 42, (0, 0, 0, 1), 3))
        self.assertEqual(value['sequence'], 42)
        self.assertEqual(value['version'], 1)
        self.assertFalse(value['simulated'])
        for quaternion in [(0, 0, 0, 0), (0, math.nan, 0, 1), (0, 0, 0, math.inf)]:
            with self.assertRaises(ValueError):
                encode_pose('test-session', 0, quaternion, 3)

    def test_real_udp_transport_and_session_restart(self):
        sessions = []
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as receiver:
            receiver.bind(('127.0.0.1', 0))
            receiver.settimeout(3)
            for _ in range(2):
                process = subprocess.Popen([sys.executable, str(Path(__file__).with_name('t265_bridge.py')),
                    '--simulate', '--seconds', '.15', '--port', str(receiver.getsockname()[1])],
                    stdout=subprocess.PIPE, stderr=subprocess.PIPE)
                packets = []
                try:
                    for _ in range(3):
                        data, peer = receiver.recvfrom(1024)
                        self.assertEqual(peer[0], '127.0.0.1')
                        packets.append(json.loads(data))
                    stdout, stderr = process.communicate(timeout=5)
                    self.assertEqual(process.returncode, 0, stderr.decode())
                    self.assertTrue(all(b['sequence'] > a['sequence'] for a, b in zip(packets, packets[1:])))
                    self.assertTrue(all(p['simulated'] for p in packets))
                    sessions.append(packets[0]['session'])
                finally:
                    if process.poll() is None:
                        process.kill()
                        process.wait()
                # 次の起動のパケットと混ざらないよう、今回の残りを回収。
                receiver.setblocking(False)
                try:
                    while receiver.recv(1024):
                        pass
                except BlockingIOError:
                    pass
                receiver.settimeout(3)
        self.assertNotEqual(sessions[0], sessions[1])

    def test_simulation_angle_argument_requires_explicit_simulation(self):
        process = subprocess.run([sys.executable, str(Path(__file__).with_name('t265_bridge.py')),
            '--angle', '70', '--seconds', '.01'], capture_output=True, timeout=5)
        self.assertEqual(process.returncode, 2)
        self.assertIn(b'--angle requires --simulate', process.stderr)


if __name__ == '__main__':
    unittest.main()

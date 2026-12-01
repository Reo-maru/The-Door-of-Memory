import math
import unittest
from wind_core import WindController, ADDRESS
from td_runtime import interpret


class WindTests(unittest.TestCase):
    def test_standalone_memory_keywords(self):
        for text, expected in [('海辺で遊んだ', .25), ('そよ風が吹く海岸', .1),
                               ('強い風', .3), ('海辺の部屋で過ごした', 0),
                               ('寂しい思い出', .08), ('楽しい思い出', .18), ('', 0)]:
            self.assertEqual(interpret(text)[0], expected)

    def setUp(self):
        self.wind = WindController()
        self.wind.receive(ADDRESS, ['session', 0, 0, 0, 0.0], 0)
        self.wind.step(0)

    def step(self, t, **kw):
        return self.wind.step(t, **dict({'armed': True, 'verified': True}, **kw))

    def receive(self, seq, t, level=0.8, active=1, phase=2):
        return self.wind.receive(ADDRESS, ['session', seq, phase, active, level], t)

    def running(self):
        for n in range(1, 11):
            self.receive(n, n * 0.1)
            result = self.step(n * 0.1)
        return result

    def test_unarmed_and_unverified_never_run(self):
        self.receive(1, 0.1)
        self.assertEqual(self.step(0.1, armed=False)['dmx'], 0)
        self.assertEqual(self.step(0.2, verified=False)['dmx'], 0)

    def test_ramp_cap_and_single_channel(self):
        self.receive(1, 0.1)
        self.assertAlmostEqual(self.step(0.1)['level'], 0.05)
        result = self.running()
        self.assertAlmostEqual(result['level'], 0.3)
        self.assertEqual(result['dmx'], 81)
        self.assertEqual(len(result['frame']), 512)
        self.assertEqual(sum(x != 0 for x in result['frame']), 1)

    def test_timeout_and_reconnect_require_rearm(self):
        self.running()
        self.assertEqual(self.step(2.1)['level'], 0)
        self.receive(11, 2.2)
        self.assertEqual(self.step(2.2)['status'], 'REARM REQUIRED')
        self.step(2.3, armed=False)
        self.assertGreater(self.step(2.4)['level'], 0)

    def test_emergency_latches(self):
        self.running()
        self.assertEqual(self.step(1.1, emergency=True)['dmx'], 0)
        self.assertEqual(self.step(1.2)['status'], 'REARM REQUIRED')

    def test_stop_is_immediate_and_respects_nonzero_stop_byte(self):
        self.running()
        self.receive(11, 1.1, level=0, active=0, phase=1)
        self.assertEqual(self.step(1.1, stop=7)['dmx'], 7)

    def test_duplicate_and_out_of_order_do_not_refresh_heartbeat(self):
        self.receive(5, 0.1)
        self.assertFalse(self.receive(5, 0.9))
        self.assertFalse(self.receive(4, 1.0))
        self.assertFalse(self.step(1.2)['fresh'])

    def test_reject_invalid_payloads(self):
        for value in (math.nan, math.inf, -1, 2, '1'):
            self.assertFalse(self.receive(1, 0.1, value))
        self.assertFalse(self.receive(1, 0.1, phase=1))
        self.assertFalse(self.wind.receive('/unrelated', [], 0.1))
        self.assertFalse(self.wind.receive(ADDRESS, ['s', 1.0, 2, 1, 0.2], 0.1))

    def test_address_512_and_invalid_mapping(self):
        self.receive(1, 0.1)
        r = self.step(0.1, address=512)
        self.assertEqual(r['frame'][511], r['dmx'])
        self.assertEqual(sum(r['frame'][:511]), 0)
        for args in ({'address': 0}, {'address': 513}, {'run_min': 200, 'run_max': 100}):
            self.assertEqual(self.step(0.2, **args)['level'], 0)

    def test_restart_session_stops_and_requires_rearm(self):
        self.running()
        self.assertFalse(self.wind.receive(ADDRESS, ['new', 0, 2, 1, 0.2], 1.1))
        self.assertTrue(self.wind.receive(ADDRESS, ['new', 0, 0, 0, 0.0], 1.1))
        self.assertTrue(self.wind.receive(ADDRESS, ['new', 1, 2, 1, 0.2], 1.2))
        self.assertEqual(self.step(1.2)['level'], 0)

    def test_complete_phase_stops(self):
        self.running()
        self.receive(11, 1.1, level=0, active=0, phase=4)
        self.assertEqual(self.step(1.1)['dmx'], 0)


if __name__ == '__main__':
    unittest.main()

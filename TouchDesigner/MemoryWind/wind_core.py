"""TouchDesignerに依存しない受信・タイムアウト・1ch DMX変換。"""
import math

ADDRESS = '/memory/wind/v1'


class WindController:
    def __init__(self):
        self.session = None
        self.sequence = -1
        self.last_receive = None
        self.last_step = None
        self.phase = 0
        self.active = False
        self.request = 0.0
        self.level = 0.0
        self.tripped = False

    def receive(self, address, args, now, timeout=1.0):
        if address != ADDRESS or len(args) != 5:
            return False
        session, sequence, phase, active, level = args
        if not isinstance(session, str) or not 1 <= len(session) <= 64:
            return False
        if any(type(x) is not int for x in (sequence, phase, active)):
            return False
        if sequence < 0 or phase not in range(6) or active not in (0, 1):
            return False
        if not isinstance(level, (int, float)) or not math.isfinite(level) or not 0 <= level <= 1:
            return False
        if active and phase != 2:
            return False
        if self.session != session:
            # 新セッションは停止パケットで開始。古い実行の風を引き継がない。
            if active or level != 0:
                return False
            if self.session is not None:
                self.tripped = True
            self.session, self.sequence = session, -1
            self.level = 0.0
        if sequence <= self.sequence:
            return False
        if self.last_receive is not None and now - self.last_receive > timeout:
            self.tripped = True
        self.sequence, self.phase = sequence, phase
        self.last_receive = now
        self.active, self.request = bool(active), float(level)
        return True

    def step(self, now, armed=False, emergency=False, verified=False, address=1,
             stop=0, run_min=6, run_max=255, cap=0.3, ramp_seconds=2.0, timeout=1.0):
        dt = 0 if self.last_step is None else max(0.0, min(now - self.last_step, 0.1))
        self.last_step = now
        valid = (all(type(x) is int for x in (address, stop, run_min, run_max)) and
                 1 <= address <= 512 and 0 <= stop <= 255 and 0 <= run_min <= run_max <= 255 and
                 all(math.isfinite(x) for x in (cap, ramp_seconds, timeout)) and
                 0 <= cap <= 1 and ramp_seconds >= 0.1 and timeout >= 0.2)
        fresh = self.last_receive is not None and now - self.last_receive <= timeout
        if not armed:
            self.tripped = False
        elif not fresh or emergency or not valid or not verified:
            self.tripped = True
        allowed = armed and verified and valid and fresh and not emergency and not self.tripped
        target = min(self.request, cap) if allowed and self.active and self.phase == 2 else 0.0
        if target <= 0:
            self.level = 0.0  # 停止指示・通信断はフェードを待たず停止値。
        else:
            self.level += max(-dt / ramp_seconds, min(target - self.level, dt / ramp_seconds))
            self.level = min(self.level, cap)
        frame = [0] * 512
        value = stop if valid else 0
        if self.level > 0:
            value = int(round(run_min + self.level * (run_max - run_min)))
        if valid:
            frame[address - 1] = value
        status = ('PROFILE REQUIRED' if not verified or not valid else
                  'EMERGENCY STOP' if emergency else 'DISARMED' if not armed else
                  'LINK TIMEOUT' if not fresh else 'REARM REQUIRED' if self.tripped else
                  'RUNNING' if self.level > 0 else 'READY / STOPPED')
        return {'level': self.level, 'dmx': value, 'fresh': fresh, 'status': status, 'frame': frame}


STATE = WindController()

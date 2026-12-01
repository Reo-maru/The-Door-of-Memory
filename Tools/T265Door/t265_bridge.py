"""T265姿勢を同じWindows PCのUnityへ送る。Unity/DMXの制御はしない。"""
import argparse
import importlib.metadata
import json
import math
import socket
import sys
import time
import uuid


def encode_pose(session, sequence, rotation, confidence, simulated=False):
    values = [float(v) for v in rotation]
    if len(values) != 4 or not all(math.isfinite(v) for v in values):
        raise ValueError('Pose rotation must have four finite values')
    norm = sum(v * v for v in values)
    if not .5 <= norm <= 1.5 or not 0 <= confidence <= 3 or sequence < 0:
        raise ValueError('Invalid quaternion, confidence, or sequence')
    return json.dumps(dict(version=1, session=session, sequence=sequence,
                           qx=values[0], qy=values[1], qz=values[2], qw=values[3],
                           confidence=int(confidence), simulated=bool(simulated), sentUnixMs=time.time() * 1000), allow_nan=False,
                      separators=(',', ':')).encode('utf-8')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--port', type=int, default=9010)
    parser.add_argument('--simulate', action='store_true', help='T265不要。閉0度と開70度を交互に送る検証用')
    parser.add_argument('--seconds', type=float, default=0, help='0=停止するまで継続')
    parser.add_argument('--angle', type=float, help='simulate専用。一定の開き角度を送る（-160〜160）')
    parser.add_argument('--serial', help='複数のT265がある場合に使用するデバイスのシリアル番号')
    args = parser.parse_args()
    if not 1024 <= args.port <= 65535 or args.seconds < 0 or not math.isfinite(args.seconds):
        parser.error('port must be 1024..65535 and seconds must be finite and non-negative')
    if args.angle is not None and (not args.simulate or not math.isfinite(args.angle) or abs(args.angle) > 160):
        parser.error('--angle requires --simulate and an angle between -160 and 160')
    pipeline = None
    started = time.monotonic()
    last_log = started - 5
    next_send = started
    session = uuid.uuid4().hex
    sequence = 0
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sender:
        try:
            if not args.simulate:
                try:
                    import pyrealsense2 as rs
                except ImportError:
                    raise RuntimeError('T265対応版pyrealsense2が必要です。SETUP_JA.txtを参照してください。')
                try:
                    version = importlib.metadata.version('pyrealsense2')
                    numbers = tuple(int(x) for x in version.split('.')[:3])
                    if numbers >= (2, 54, 0):
                        raise RuntimeError('このSDKはT265用ではありません。検証済みの2.50.0系を使用してください。')
                except importlib.metadata.PackageNotFoundError:
                    pass  # 公式SDKから手動配置したPythonモジュールの場合。
                pipeline = rs.pipeline()
                config = rs.config()
                devices = [d for d in rs.context().query_devices()
                           if 'T265' in d.get_info(rs.camera_info.name)]
                if args.serial:
                    devices = [d for d in devices if d.get_info(rs.camera_info.serial_number) == args.serial]
                if len(devices) != 1:
                    raise RuntimeError('T265を1台接続してください。複数接続時は--serialで選択します。USB接続と対応SDKを確認してください。')
                config.enable_device(devices[0].get_info(rs.camera_info.serial_number))
                config.enable_stream(rs.stream.pose)
                pipeline.start(config)
                print('T265 connected. Sending pose to Unity on this PC; close door, then calibrate in Unity.')
            else:
                print('SIMULATION ONLY. Unity must explicitly allow simulated input in the Editor.')
            while not args.seconds or time.monotonic() - started < args.seconds:
                if args.simulate:
                    angle = args.angle if args.angle is not None else (0 if int((time.monotonic() - started) / 5) % 2 == 0 else 70)
                    radians = math.radians(angle) / 2
                    rotation = (0, -math.sin(radians), 0, math.cos(radians))
                    confidence = 3
                else:
                    frames = pipeline.wait_for_frames(1000)
                    pose_frame = frames.get_pose_frame()
                    if not pose_frame:
                        continue
                    pose = pose_frame.get_pose_data()
                    rotation = (pose.rotation.x, pose.rotation.y, pose.rotation.z, pose.rotation.w)
                    confidence = pose.tracker_confidence
                now = time.monotonic()
                if now >= next_send:
                    data = encode_pose(session, sequence, rotation, confidence, simulated=args.simulate)
                    sender.sendto(data, ('127.0.0.1', args.port))
                    sequence += 1
                    next_send = now + 1 / 60
                if now - last_log >= 5:
                    print('Pose stream active; confidence:', confidence, '(0=lost, 3=high)')
                    last_log = now
                if args.simulate:
                    time.sleep(1 / 120)
        except KeyboardInterrupt:
            print('Stopped. Unity will invalidate this pose stream after its timeout.')
        except (RuntimeError, ValueError, OSError) as error:
            print('T265 bridge stopped:', error, file=sys.stderr)
            return 1
        finally:
            if pipeline is not None:
                try:
                    pipeline.stop()
                except RuntimeError:
                    pass
    return 0


if __name__ == '__main__':
    raise SystemExit(main())

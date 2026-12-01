"""実機へ一切送信せず、UnityのOSCをローカルで記録する。TDと同時に同じポートを使わない。"""
import argparse
import json
import socket
import struct
import time
from wind_core import WindController, ADDRESS


def decode(data):
    def string(offset):
        end = data.index(b'\0', offset)
        return data[offset:end].decode('utf-8'), (end + 4) & ~3
    address, pos = string(0)
    types, pos = string(pos)
    if address != ADDRESS or types != ',siiif':
        raise ValueError('Unexpected OSC protocol')
    session, pos = string(pos)
    if len(data) != pos + 16:
        raise ValueError('Unexpected OSC length')
    seq, phase, active, level = struct.unpack('>iiif', data[pos:])
    return address, [session, seq, phase, active, level]


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--port', type=int, default=9000)
    parser.add_argument('--seconds', type=float, default=120)
    parser.add_argument('--output', default='/tmp/memory-wind-probe.jsonl')
    args = parser.parse_args()
    wind = WindController()
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.bind(('127.0.0.1', args.port))
    sock.settimeout(0.1)
    start = time.monotonic()
    previous = None
    print('OSC receive-only probe listening on loopback:', args.port, flush=True)
    with open(args.output, 'w', encoding='utf-8') as output:
        while time.monotonic() - start < args.seconds:
            try:
                data, peer = sock.recvfrom(2048)
                address, values = decode(data)
                now = time.monotonic()
                accepted = wind.receive(address, values, now)
                row = dict(t=round(now - start, 3), values=values, accepted=accepted)
                output.write(json.dumps(row) + '\n')
                output.flush()
                state = (values[2], values[3], round(values[4], 3))
                if state != previous:
                    print(row, flush=True)
                    previous = state
            except socket.timeout:
                pass
    sock.close()


if __name__ == '__main__':
    main()

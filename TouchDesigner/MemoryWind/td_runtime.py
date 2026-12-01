"""TouchDesignerノードとの薄い接続。停止監視は描画フレームごとに実行。"""
import time
import uuid

LOCAL_SESSION = uuid.uuid4().hex
LOCAL_SEQUENCE = 0
LOCAL_RUNNING = False
LOCAL_LEVEL = 0.0
LOCAL_REASON = '入力待ち'


def interpret(text):
    groups = [
        (0, '無風・室内', ('無風', '風がない', '風はない', '風もない', '風がなかった', '風のない', '風を感じない', '風が吹かない', '室内', '部屋', '教室', '図書館', '家の中')),
        (.3, '強い風の記憶', ('台風', '嵐', '暴風', '強風', '強い風', '風が強', '風の強')),
        (.1, 'そよ風', ('そよ風', '微風', '優しい風', 'やさしい風', '穏やかな風', 'おだやかな風')),
        (.25, '海辺の風', ('海辺', '海岸', '砂浜', '潮風', '浜辺', 'ビーチ', '海に', '海で', '海へ', '海沿い')),
        (.22, '開けた場所の風', ('山頂', '高原', '草原', '屋上', '橋の上')),
        (.12, '緑の中の風', ('公園', '木陰', '森林', '林の中', '森の中', '散歩')),
        (.08, '静かな記憶', ('寂し', 'さびし', '悲し', '切な', '孤独', '一人', 'ひとり')),
        (.18, '明るい記憶', ('楽し', '嬉し', 'うれし', '笑', '幸せ', '明る')),
    ]
    for level, reason, words in groups:
        if any(word in text for word in words):
            return level, reason
    return (.12, '懐かしい記憶') if text.strip() else (0, '記憶を入力してください')


def pulse(comp, name):
    global LOCAL_RUNNING, LOCAL_LEVEL, LOCAL_REASON
    if name == 'Stopwind':
        LOCAL_RUNNING = False
        comp.par.Arm = False
    elif name == 'Startwind' and comp.par.Source.eval() == 'memory':
        if comp.par.Emergency.eval():
            LOCAL_REASON = 'Emergency Stopを解除してから開始してください'
            return
        LOCAL_LEVEL, LOCAL_REASON = interpret(str(comp.par.Memorytext.eval()))
        # 再開操作を明示的な再Armとして扱う。
        comp.par.Arm = False
        comp.op('dmx_frame').cook(force=True)
        LOCAL_RUNNING = True
        comp.par.Arm = True
    comp.op('dmx_frame').cook(force=True)


def reset(comp):
    global LOCAL_SESSION, LOCAL_SEQUENCE, LOCAL_RUNNING, LOCAL_LEVEL, LOCAL_REASON
    LOCAL_SESSION, LOCAL_SEQUENCE = uuid.uuid4().hex, 0
    LOCAL_RUNNING, LOCAL_LEVEL, LOCAL_REASON = False, 0.0, '入力待ち'
    comp.par.Arm = False
    comp.par.Hardwareenabled = False
    module = comp.op('wind_core').module
    module.STATE = module.WindController()
    comp.op('dmx_frame').cook(force=True)


def receive(comp, address, args, sender_ip):
    if comp.par.Source.eval() != 'osc':
        return
    if sender_ip != str(comp.par.Senderip.eval()):
        return
    comp.op('wind_core').module.STATE.receive(address, args, time.monotonic(), float(comp.par.Timeout))


def cook(script_op):
    global LOCAL_SEQUENCE
    comp = script_op.parent()
    p = comp.par
    now = time.monotonic()
    state = comp.op('wind_core').module.STATE
    standalone = p.Source.eval() == 'memory'
    if standalone:
        active = int(LOCAL_RUNNING and LOCAL_LEVEL > 0 and bool(p.Arm))
        if state.session != LOCAL_SESSION:
            state.receive('/memory/wind/v1', [LOCAL_SESSION, 0, 0, 0, 0.0], now)
            LOCAL_SEQUENCE = 1
        state.receive('/memory/wind/v1', [LOCAL_SESSION, LOCAL_SEQUENCE, 2 if LOCAL_RUNNING else 0,
                      active, LOCAL_LEVEL if active else 0.0], now, float(p.Timeout))
        LOCAL_SEQUENCE += 1
    # 未接続時は既知のAF-3プロファイルでプレビュー。実機ON時はモード確認が必要。
    preview = not bool(p.Hardwareenabled)
    result = comp.op('wind_core').module.STATE.step(
        now, armed=bool(p.Arm), emergency=bool(p.Emergency),
        verified=preview or bool(p.Profileverified), address=int(p.Dmxaddress), stop=int(p.Stopvalue),
        run_min=int(p.Runmin), run_max=int(p.Runmax), cap=float(p.Cap),
        ramp_seconds=float(p.Ramp), timeout=float(p.Timeout))
    script_op.clear()
    script_op.numSamples = 1
    for index, value in enumerate(result['frame']):
        script_op.appendChan('dmx{:03d}'.format(index + 1))[0] = value
    table = comp.op('status')
    table.clear()
    for row in [('status', result['status']), ('osc_fresh', int(result['fresh'])),
                ('source', p.Source.eval()), ('memory_reason', LOCAL_REASON if standalone else 'OSC'),
                ('request_output', round(result['level'], 3)), ('fan_dmx_byte', result['dmx']),
                ('hardware_enabled', int(p.Hardwareenabled)), ('dmx_address', int(p.Dmxaddress))]:
        table.appendRow(row)

"""TouchDesigner Textportから実行。ROOTを指定し、同じフォルダーのファイルをノードへ埋め込む。"""
from pathlib import Path

# Textport: ROOT = '/.../TouchDesigner/MemoryWind'; exec(open(ROOT + '/build_memory_wind.py').read())
root = Path(ROOT)
parent_comp = op('/project1')
if parent_comp is None:
    raise RuntimeError('/project1 を用意してください。')
if parent_comp.op('memory_wind') is not None:
    raise RuntimeError('memory_wind は既にあります。既存ネットワークを上書きしません。')

comp = parent_comp.create(baseCOMP, 'memory_wind')
comp.nodeX, comp.nodeY = 0, -200
page = comp.appendCustomPage('Experience')


def parameter(kind, name, label, value, low=None, high=None):
    p = getattr(page, 'append' + kind)(name, label=label)[0]
    p.default = value
    p.val = value
    if low is not None:
        p.min, p.clampMin = low, True
    if high is not None:
        p.max, p.clampMax = high, True
    return p


source = page.appendMenu('Source', label='Input Source')[0]
source.menuNames = ['memory', 'osc']
source.menuLabels = ['Memory Text (standalone)', 'OSC (external)']
source.default = 'memory'
source.val = 'memory'
parameter('Str', 'Memorytext', 'Memory Text', '海辺で友達と過ごした思い出')
page.appendPulse('Startwind', label='START / Apply Memory')
page.appendPulse('Stopwind', label='STOP')
parameter('Toggle', 'Arm', 'Arm Wind', False)
parameter('Toggle', 'Emergency', 'Emergency Stop (software)', False)
parameter('Float', 'Cap', 'Maximum Normalized Request', 0.3, 0, 1)
parameter('Float', 'Ramp', 'Seconds for 0 to 1', 2.0, 0.1, 10)
page = comp.appendCustomPage('AF3 Hardware')
parameter('Toggle', 'Profileverified', 'AF-3 1ch Mode / Address Verified', False)
parameter('Toggle', 'Hardwareenabled', 'Enable Physical DMX Output', False)
parameter('Int', 'Dmxaddress', 'Fan Speed DMX Address', 1, 1, 512)
parameter('Int', 'Stopvalue', 'Verified Stop Byte', 0, 0, 255)
parameter('Int', 'Runmin', 'Verified Minimum Run Byte', 6, 0, 255)
parameter('Int', 'Runmax', 'Verified Maximum Run Byte', 255, 0, 255)
page = comp.appendCustomPage('OSC Optional')
parameter('Int', 'Oscport', 'OSC Port', 9000, 1024, 65535)
parameter('Str', 'Senderip', 'Unity Sender IPv4', '127.0.0.1')
parameter('Float', 'Timeout', 'OSC Timeout Seconds', 1.0, 0.2, 5)

core = comp.create(textDAT, 'wind_core')
core.text = (root / 'wind_core.py').read_text(encoding='utf-8')
runtime = comp.create(textDAT, 'runtime')
runtime.text = (root / 'td_runtime.py').read_text(encoding='utf-8')
status = comp.create(tableDAT, 'status')
status.appendRow(['status', 'DISARMED / DMX OUTPUT OFF'])

osc_callbacks = comp.create(textDAT, 'osc_callbacks')
osc_callbacks.text = '''def onReceiveOSC(dat, rowIndex, message, bytes, timeStamp, address, args, peer):
    dat.parent().op('runtime').module.receive(dat.parent(), address, args, peer.address)
    return
'''
osc = comp.create(oscinDAT, 'unity_osc')
osc.par.active = False
osc.par.protocol = 'msging'
osc.par.port.expr = "parent().par.Oscport"
osc.par.callbacks = osc_callbacks
osc.par.addscope = '/memory/wind/v1'
osc.par.maxlines = 20
osc.par.active.expr = "parent().par.Source == 'osc'"

cook_callbacks = comp.create(textDAT, 'dmx_callbacks')
cook_callbacks.text = '''def onCook(scriptOp):
    scriptOp.parent().op('runtime').module.cook(scriptOp)
    return
'''
frame = comp.create(scriptCHOP, 'dmx_frame')
frame.par.callbacks = cook_callbacks
dmx = comp.create(dmxoutCHOP, 'dmx_out')
dmx.par.active = False
dmx.par.interface = 'artnet'
dmx.par.format = 'packetpersample'
dmx.par.rate = 30
dmx.par.netaddress = '127.0.0.1'
dmx.inputConnectors[0].connect(frame)
# Disarm後も送信を継続し、機器へ「停止値」を渡す。ArmでActiveを切らない。
dmx.par.active.expr = 'parent().par.Hardwareenabled and parent().par.Profileverified'

controls = comp.create(parameterexecuteDAT, 'control_events')
controls.par.op = comp
controls.par.pars = 'Startwind Stopwind Source'
controls.par.onpulse = True
controls.par.valuechange = True
controls.text = '''def onPulse(par):
    par.owner.op('runtime').module.pulse(par.owner, par.name)
    return

def onValueChange(par, prev):
    if par.name == 'Source':
        par.owner.op('runtime').module.reset(par.owner)
    return
'''

execute = comp.create(executeDAT, 'watchdog')
execute.text = '''def onStart():
    me.parent().op('runtime').module.reset(me.parent())
    return

def onCreate():
    onStart()
    return

def onFrameStart(frame):
    me.parent().op('dmx_frame').cook(force=True)
    return

def onPlayStateChange(state):
    if not state:
        me.parent().par.Arm = False
        me.parent().op('dmx_frame').cook(force=True)
    return

def onExit():
    me.parent().par.Arm = False
    me.parent().op('dmx_frame').cook(force=True)
    return
'''
execute.par.start = True
execute.par.create = True
execute.par.framestart = True
execute.par.playstatechange = True
execute.par.exit = True
runtime.module.reset(comp)
for index, node in enumerate(comp.children):
    node.nodeX = (index % 4) * 220
    node.nodeY = -(index // 4) * 150
print('Created /project1/memory_wind. Hardware output OFF. Read README.md before enabling.')

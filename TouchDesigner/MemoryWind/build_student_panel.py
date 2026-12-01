"""student.toe 内に単体操作パネルを作る。既存memory_windネットワークが前提。"""
comp = op('/project1/memory_wind')
page = next(p for p in comp.customPages if p.name == 'Experience')
labels = {
    'Memorytext': '記憶の文章', 'Startwind': '開始 / 記憶を反映', 'Stopwind': '停止',
    'Emergency': 'ソフトウェア緊急停止', 'Cap': '風量要求の上限',
    'Ramp': '立ち上がり時間 (0→1秒)',
}
for name, label in labels.items():
    getattr(comp.par, name).label = label
preset = page.appendMenu('Preset', label='入力例')[0]
preset.menuNames = ['custom', 'sea', 'breeze', 'strong', 'room']
preset.menuLabels = ['自分で入力', '海辺の思い出', 'そよ風の思い出', '強い風の思い出', '室内の思い出']
preset.val = 'custom'
for name, label, key in [('State', '状態', 'status'), ('Reason', '記憶の判定', 'memory_reason'),
                          ('Level', '風量要求 (0〜1)', 'request_output'),
                          ('Dmxbyte', 'AF-3 DMX値', 'fan_dmx_byte'),
                          ('Hardware', '実機出力 (0=OFF)', 'hardware_enabled')]:
    p = page.appendStr(name, label=label)[0]
    p.expr = "op('/project1/memory_wind/status')['%s', 1].val" % key
    p.readOnly = True
page.sort('Preset', 'Memorytext', 'Startwind', 'Stopwind', 'Emergency', 'Cap', 'Ramp',
          'State', 'Reason', 'Level', 'Dmxbyte', 'Hardware', 'Arm', 'Source')

events = comp.op('control_events')
events.par.pars = 'Startwind Stopwind Source Preset'
events.text = '''def onPulse(par):
    par.owner.op('runtime').module.pulse(par.owner, par.name)
    return

def onValueChange(par, prev):
    c = par.owner
    if par.name == 'Source':
        c.op('runtime').module.reset(c)
    if par.name == 'Preset':
        texts = {'sea': '海辺で友達と過ごした思い出', 'breeze': 'そよ風が吹く公園を散歩した',
                 'strong': '強い風が吹いていた日の思い出', 'room': '部屋で家族と過ごした思い出'}
        if par.eval() in texts:
            c.par.Memorytext = texts[par.eval()]
    return
'''

panel = op('/project1').create(parameterCOMP, 'AF3_CONTROL_PANEL')
panel.par.op = comp
panel.par.w = 1000
panel.par.h = 560
panel.par.header = False
panel.par.pagenames = False
panel.par.builtin = False
panel.par.custom = True
panel.par.allowexpand = False
panel.par.pagescope = 'Experience'
panel.par.parscope = 'Preset Memorytext Startwind Stopwind Emergency Cap Ramp State Reason Level Dmxbyte Hardware'
panel.par.combinescopes = 'all'
panel.nodeX, panel.nodeY = 340, -200
panel.viewer = True
comp.currentPage = 'Experience'
print('Standalone AF-3 control panel created. Physical output remains OFF.')

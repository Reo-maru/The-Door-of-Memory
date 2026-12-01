"""TouchDesigner Textportで実行する受信不要の実機OFFテスト。"""
c = op('/project1/memory_wind')
assert not c.par.Hardwareenabled.eval()
assert not c.op('dmx_out').par.active.eval()
assert not c.op('unity_osc').par.active.eval()
cases = [('海辺で友達と過ごした思い出', 68), ('そよ風が吹いた', 31),
         ('強い風が吹いていた', 81), ('海辺の部屋で過ごした', 0)]
test = c.create(textDAT, 'standalone_test') if c.op('standalone_test') is None else c.op('standalone_test')
test.text = '''CASES = [('海辺で友達と過ごした思い出', 68), ('そよ風が吹いた', 31),
         ('強い風が吹いていた', 81), ('海辺の部屋で過ごした', 0)]
def start(index=0):
    c = op('/project1/memory_wind')
    if index == len(CASES):
        c.par.Stopwind.pulse()
        c.par.Memorytext = CASES[0][0]
        c.op('dmx_frame').cook(force=True)
        assert int(c.op('dmx_frame')[0][0]) == 0
        assert not c.op('dmx_out').par.active.eval()
        assert not c.op('unity_osc').par.active.eval()
        errors = [(n.path, n.errors()) for n in c.findChildren() if n.errors()]
        assert not errors, errors
        print('AF3 STANDALONE PASS: 4 memory cases / STOP / no OSC / no physical DMX / no node errors')
        return
    c.par.Memorytext = CASES[index][0]
    c.par.Startwind.pulse()
    run("op('/project1/memory_wind/standalone_test').module.check(%d)" % index, delayMilliSeconds=1500)

def check(index):
    c = op('/project1/memory_wind')
    c.op('dmx_frame').cook(force=True)
    actual = int(c.op('dmx_frame')[0][0])
    assert actual == CASES[index][1], (index, actual, CASES[index][1])
    print('AF3 case', index + 1, 'DMX', actual, 'PASS')
    c.par.Stopwind.pulse()
    run("op('/project1/memory_wind/standalone_test').module.after_stop(%d)" % index, delayFrames=2)

def after_stop(index):
    c = op('/project1/memory_wind')
    c.op('dmx_frame').cook(force=True)
    assert int(c.op('dmx_frame')[0][0]) == 0
    start(index + 1)
'''
test.module.start()

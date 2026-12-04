"""Records when each new desktop frame reaches the primary screen, for a while. Numbers only.

    python framegaps.py <seconds> <out.csv> <ready-file>

Writes the ready file once desktop duplication is set up, then one row per desktop update:
present time (ms, QPC clock), how many updates Windows folded into it (2 or more means this
tool missed one, not the screen), and how much of the screen it changed (Launchpad's one-pixel
keep-awake window changes every 30 ms by itself, so tiny updates can be told apart from motion).
"""
import ctypes as C, sys, time, uuid
from ctypes import wintypes as W

P = C.c_void_p; U = C.c_uint32; I = C.c_int32
def api(dll, name, result, *types):
    f = getattr(dll, name); f.restype = result; f.argtypes = types; return f
DX = C.WinDLL("dxgi"); D3 = C.WinDLL("d3d11"); U32 = C.WinDLL("user32"); K32 = C.WinDLL("kernel32")
factory1 = api(DX, 'CreateDXGIFactory1', I, P, C.POINTER(P))
new_device = api(D3, 'D3D11CreateDevice', I, P, I, P, U, P, U, U, C.POINTER(P), C.POINTER(U), C.POINTER(P))
qpf = api(K32, 'QueryPerformanceFrequency', I, C.POINTER(C.c_longlong))
U32.SetThreadDpiAwarenessContext.restype = P; U32.SetThreadDpiAwarenessContext.argtypes = [P]
U32.SetThreadDpiAwarenessContext(P(-4))
GUID = lambda s: C.create_string_buffer(uuid.UUID(s).bytes_le)
fq = C.c_longlong(); qpf(C.byref(fq))

def call(obj, slot, ret, defs, *args):
    table = C.cast(obj, C.POINTER(C.POINTER(P))).contents
    return C.WINFUNCTYPE(ret, P, *defs)(table[slot])(obj, *args)
def checked(hr, what):
    if hr < 0: raise RuntimeError('%s: 0x%08X' % (what, hr & 0xffffffff))
def release(o):
    if o and o.value: call(o, 2, U, ()); o.value = None
def qi(obj, iid):
    out = P(); checked(call(obj, 0, I, (P, C.POINTER(P)), GUID(iid), C.byref(out)), 'QueryInterface'); return out

class FrameInfo(C.Structure):
    _fields_ = [('present', C.c_longlong), ('mouse', C.c_longlong), ('frames', U), ('coalesced', I), ('masked', I),
                ('x', I), ('y', I), ('visible', I), ('metadata', U), ('pointerShape', U)]

def main():
    seconds, out_path, ready = float(sys.argv[1]), sys.argv[2], sys.argv[3]
    factory = P(); adapter = P(); out = P(); dev = P(); ctx = P(); dupl = P()
    checked(factory1(GUID('770aae78-f26f-4dba-a829-253c83d1b387'), C.byref(factory)), 'factory')
    checked(call(factory, 12, I, (U, C.POINTER(P)), 0, C.byref(adapter)), 'adapter')
    checked(call(adapter, 7, I, (U, C.POINTER(P)), 0, C.byref(out)), 'output')
    level = U()
    checked(new_device(adapter, 0, None, 32, None, 0, 7, C.byref(dev), C.byref(level), C.byref(ctx)), 'device')
    out1 = qi(out, '00cddea8-939b-4b83-a340-a685226666cc')
    checked(call(out1, 22, I, (P, C.POINTER(P)), dev, C.byref(dupl)), 'DuplicateOutput')
    rows = []
    open(ready, 'w').close()
    start = time.perf_counter()
    while time.perf_counter() - start < seconds:
        info = FrameInfo(); res = P()
        hr = call(dupl, 8, I, (U, P, C.POINTER(P)), 50, C.byref(info), C.byref(res))
        if hr & 0xffffffff == 0x887a0027: continue
        checked(hr, 'AcquireNextFrame')
        if info.present:
            area = 0
            if info.metadata:
                need = U()
                buf = (W.RECT * 64)()
                if call(dupl, 9, I, (U, P, C.POINTER(U)), C.sizeof(buf), buf, C.byref(need)) >= 0:
                    for r in buf[:need.value // C.sizeof(W.RECT)]: area += (r.right - r.left) * (r.bottom - r.top)
                else: area = -1
            rows.append((info.present * 1000.0 / fq.value, int(info.frames), area))
        release(res); call(dupl, 14, I, ())
    with open(out_path, 'w') as f:
        f.write('present_ms,frames,area\n')
        for t, n, a in rows: f.write('%.3f,%d,%d\n' % (t, n, a))
    for o in (dupl, out1, ctx, dev, out, adapter, factory): release(o)

main()

"""Records every desktop update for a while, with a small copy of each picture (every 6th pixel).

    python framepix.py <seconds> <out.npz> <ready-file>

Saves times (ms, QPC clock), changed area, frames folded in, and the small pictures (BGRA). Needs
numpy. Heavier than framegaps.py: use it to see what changed (a flicker, a dip), not to count
held frames.
"""
import ctypes as C, sys, time, uuid
from ctypes import wintypes as W
import numpy as np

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
STEP = 6

def call(obj, slot, ret, defs, *args):
    table = C.cast(obj, C.POINTER(C.POINTER(P))).contents
    return C.WINFUNCTYPE(ret, P, *defs)(table[slot])(obj, *args)
def checked(hr, what):
    if hr < 0: raise RuntimeError('%s: 0x%08X' % (what, hr & 0xffffffff))
def release(o):
    if o and o.value: call(o, 2, U, ()); o.value = None
def qi(obj, iid):
    out = P(); checked(call(obj, 0, I, (P, C.POINTER(P)), GUID(iid), C.byref(out)), 'QueryInterface'); return out

class OutputDesc(C.Structure):
    _fields_ = [('name', W.WCHAR * 32), ('area', W.RECT), ('attached', I), ('rotation', U), ('monitor', P)]
class FrameInfo(C.Structure):
    _fields_ = [('present', C.c_longlong), ('mouse', C.c_longlong), ('frames', U), ('coalesced', I), ('masked', I),
                ('x', I), ('y', I), ('visible', I), ('metadata', U), ('pointerShape', U)]
class TexDesc(C.Structure):
    _fields_ = [('Width', U), ('Height', U), ('MipLevels', U), ('ArraySize', U), ('Format', U), ('Count', U), ('Quality', U),
                ('Usage', U), ('BindFlags', U), ('CPUAccessFlags', U), ('MiscFlags', U)]
class Mapped(C.Structure):
    _fields_ = [('pData', P), ('RowPitch', U), ('DepthPitch', U)]

def main():
    seconds, out_path, ready = float(sys.argv[1]), sys.argv[2], sys.argv[3]
    factory = P(); adapter = P(); out = P(); dev = P(); ctx = P(); dupl = P(); staging = P()
    checked(factory1(GUID('770aae78-f26f-4dba-a829-253c83d1b387'), C.byref(factory)), 'factory')
    checked(call(factory, 12, I, (U, C.POINTER(P)), 0, C.byref(adapter)), 'adapter')
    checked(call(adapter, 7, I, (U, C.POINTER(P)), 0, C.byref(out)), 'output')
    desc = OutputDesc(); checked(call(out, 7, I, (C.POINTER(OutputDesc),), C.byref(desc)), 'desc')
    sw, sh = desc.area.right - desc.area.left, desc.area.bottom - desc.area.top
    level = U()
    checked(new_device(adapter, 0, None, 32, None, 0, 7, C.byref(dev), C.byref(level), C.byref(ctx)), 'device')
    out1 = qi(out, '00cddea8-939b-4b83-a340-a685226666cc')
    checked(call(out1, 22, I, (P, C.POINTER(P)), dev, C.byref(dupl)), 'DuplicateOutput')
    td = TexDesc(sw, sh, 1, 1, 87, 1, 0, 3, 0, 0x20000, 0)
    checked(call(dev, 5, I, (C.POINTER(TexDesc), P, C.POINTER(P)), C.byref(td), None, C.byref(staging)), 'staging')
    times, areas, folded, pics = [], [], [], []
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
                need = U(); buf = (W.RECT * 64)()
                if call(dupl, 9, I, (U, P, C.POINTER(U)), C.sizeof(buf), buf, C.byref(need)) >= 0:
                    for r in buf[:need.value // C.sizeof(W.RECT)]: area += (r.right - r.left) * (r.bottom - r.top)
                else: area = -1
            tex = qi(res, '6f15aaf2-d208-4e89-9ab4-489535d34f9c')
            call(ctx, 47, None, (P, P), staging, tex)
            release(tex)
            m = Mapped()
            checked(call(ctx, 14, I, (P, U, U, U, C.POINTER(Mapped)), staging, 0, 1, 0, C.byref(m)), 'Map')
            raw = np.ctypeslib.as_array(C.cast(m.pData, C.POINTER(C.c_uint8)), shape=(sh, m.RowPitch))
            pics.append(raw[::STEP, :sw * 4].reshape(-1, sw, 4)[:, ::STEP].copy())
            call(ctx, 15, None, (P, U), staging, 0)
            times.append(info.present * 1000.0 / fq.value); areas.append(area); folded.append(int(info.frames))
        release(res); call(dupl, 14, I, ())
    np.savez(out_path, t=np.array(times), area=np.array(areas), frames=np.array(folded), pics=np.array(pics))
    for o in (staging, dupl, out1, ctx, dev, out, adapter, factory): release(o)

main()

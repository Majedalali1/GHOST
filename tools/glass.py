"""Builds Assets/glass.ps from Glass.hlsl with the compiler that comes with Windows. Run it after changing the .hlsl."""
import ctypes, pathlib, sys
root = pathlib.Path(__file__).resolve().parent.parent
src = (root / "Glass.hlsl").read_bytes()
d3d = ctypes.WinDLL("d3dcompiler_47.dll")
code, err = ctypes.c_void_p(), ctypes.c_void_p()
hr = d3d.D3DCompile(src, ctypes.c_size_t(len(src)), b"Glass.hlsl", None, None, b"main", b"ps_3_0", 1 << 15, 0, ctypes.byref(code), ctypes.byref(err))
def blob(p):
    vt = ctypes.cast(p, ctypes.POINTER(ctypes.POINTER(ctypes.c_void_p))).contents
    at = ctypes.WINFUNCTYPE(ctypes.c_void_p, ctypes.c_void_p)(vt[3])(p); n = ctypes.WINFUNCTYPE(ctypes.c_size_t, ctypes.c_void_p)(vt[4])(p)
    return ctypes.string_at(at, n)
if err: print(blob(err).decode(errors="replace"))
if hr < 0: sys.exit(f"failed: 0x{hr & 0xFFFFFFFF:08X}")
out = blob(code)
(root / "Assets" / "glass.ps").write_bytes(out)
print("Assets/glass.ps", len(out), "bytes")

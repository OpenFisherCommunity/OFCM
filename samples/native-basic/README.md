# OFCM Native Sample

Build on Windows x64 with CMake and a compatible C compiler:

```powershell
cmake -S . -B build -A x64
cmake --build build --config Release
Copy-Item build\Release\ofcm_native_sample.dll .
```

Copy this directory under `Mods/OFCM/` in a disposable private-server client. The sample
only validates the ABI and resolves `GameAssembly.dll`; it intentionally installs no
Hook. See `docs/NATIVE_MOD_ABI.md` before adding inline patches.

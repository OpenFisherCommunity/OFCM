# OFCM Native Scene Tool

`ofcm_native_scene.py` owns the semantic `globalgamemanagers` merge used by
`managedScenes` mods.

It requires Python 3.10+ and the UnityPy dependency documented in
`client/tools/bundle/requirements.txt`.

The tool never reads a mod-provided `globalgamemanagers`. The caller must pass a
clean baseline and the build-index assignments allocated by OFCM. Across mods,
the first custom RF4 scene becomes `level29`, the next becomes `level30`, and so
on. The output is verified before it is returned to the native patch
transaction.

```powershell
$py = .\.deps\bundle-tool-venv\Scripts\python.exe
& $py client\tools\native\ofcm_native_scene.py inspect `
  --baseline <game>\.ofcm\native\baseline\globalgamemanagers
& $py client\tools\native\ofcm_native_scene.py merge --request <request.json>
```

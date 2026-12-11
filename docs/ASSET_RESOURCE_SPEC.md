# OFCM Asset And Resource Integration Rules

This document defines the stable namespace and conflict rules used when multiple OFCM mods are enabled.

## Content IDs

Every content entry must be globally unique and owned by the declaring mod:

```text
<mod-id>.<content-kind>.<local-name>
```

A content ID outside the owning mod namespace is rejected before the mod is loaded.

## Asset Bundles

Every file-backed asset and map scene declares:

- `bundleFile`: path relative to the owning mod directory;
- `assetPath` or `sceneAssetPath`: path inside that bundle;
- `sha256`: exact SHA-256 of the bundle bytes;
- `unityVersion`: Unity version used to build the bundle;
- `bundleDependencies`: explicit OFCM content IDs for required bundles.

The same `bundleFile + assetPath` pair may be registered by only one mod. If two mods need the same resource, one mod must export it and the other must declare a dependency instead of registering a duplicate resource.

## Asset Overrides

An asset override is identified by:

```text
sourceBundle + sourceAssetId
```

This key is global. Two mods may not claim the same source asset. This prevents enable order from silently deciding which model, texture, or map thumbnail wins.

## Map Identity

The following map identities are global and case-insensitive:

- `mapKey`
- `sceneName`
- `serverLocationKey`

Two maps owned by different mods may not share any of these values. An OFCM map bundle must use a unique streamed scene path and must expose that path through `GetAllScenePaths()`.

## Fish And Items

The following keys are global:

- fish: `fishKey`
- item: `systemId`
- item: `numericId` when present

Numeric item IDs must be contiguous with the running game catalog. Mods should not reuse a numeric ID already claimed by another mod or by the game.

## Conflict Behavior

Conflicts are deterministic and fail the affected mod load with an explicit `OFCM ... conflict` error. OFCM does not silently choose a winner based on filesystem or load order. This keeps diagnostics stable when several mods are enabled.


## Native Client Patches

Some RF4 assets, especially native Unity scene files, cannot be represented safely as a
standalone AssetBundle. Such mods declare a pre-launch native client patch under
`client.native`.

### File ownership

Every native target path is global and case-insensitive. The same target path may be
written by only one enabled mod. Native patches are installed before the game starts and
must include:

- `path`: path relative to the game root;
- `source`: file path relative to the mod directory;
- `baseSha256`: expected original file hash (required when the target already exists);
- `targetSha256`: exact hash of the source file;
- `backup: true` for every existing target;
- a stable owner-scoped `id`.

The installer must stage and hash all sources before changing the game directory. It
must back up every existing target and record a transaction under
`<game>/.ofcm/native/state.json`. Applying a different transaction without restoring the
current one is rejected.

### Build scenes

`client.native.buildScenes` reserves scene identities before installation:

- `sceneName`
- `sceneAssetPath`
- `sceneBuildIndex`
- `sceneFile`

`sceneName`, `sceneAssetPath`, `sceneBuildIndex`, and `sceneFile` are globally unique.
A mod that declares a build scene must also provide a native patch for
`rf4_x64_Data/globalgamemanagers`; the installer does not guess or merge BuildSettings
silently.

Multiple mods that need the same `globalgamemanagers` must be handled by a future
semantic BuildSettings merge. Until that exists, the installer fails deterministically
instead of using last-writer-wins.

### Region

Native patches may declare `client.native.region`, for example `CN`. The pre-launch
launcher must pass `-region <value>` to `rf4_x64.exe`; otherwise the game can fail during
localization/startup even if the files themselves are correct.

### Restore

`Rf4.Ofcm.Cli native restore --game-dir <game>` restores the recorded originals. Restore
is intentionally explicit and must be run while the game is not running.

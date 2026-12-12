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

Numeric item IDs are not mod-owned identities. OFCM allocates them on the client against
the live catalog, sorts items by stable content ID, persists the result under
`<mods>/.ofcm/content/item-bindings.json`, and submits the effective `systemId -> numericId`
map to the server. Mod content files should omit `numericId`; explicit legacy values are
ignored by the injector and never establish ownership.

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

Legacy Workshop resources may use `mode: "qdp"`. OFCM resolves QDP1 COPY operations
against the exact verified base file, appends LITERAL operations, and verifies the final
`targetSha256` in staging before touching the game directory. QDP is a transport format,
not an ownership boundary: item IDs, scene indexes, and shared target paths remain under
OFCM allocation/conflict control.

### Managed scenes

Map mods declare `client.native.managedScenes` with only:

- `sceneName`;
- `sceneAssetPath`;
- `source`, the raw Unity scene SerializedFile inside the Mod.

They also declare the clean `client.native.baseline.globalgamemanagersSha256`. OFCM:

1. bootstraps and verifies one clean `globalgamemanagers` baseline;
2. allocates persistent build indexes in `<game>/.ofcm/native/scene-bindings.json`;
3. copies each scene source to `rf4_x64_Data/level<buildIndex>`;
4. appends all scene paths to one merged BuildSettings list;
5. stages, hashes, applies, and backs up the complete transaction.

No Mod may target `rf4_x64_Data/globalgamemanagers` while using `managedScenes`. Scene
names and Unity scene paths remain globally unique; build indexes are allocated by OFCM
and must not be declared by Mods. This lets independent map Mods coexist instead of
overwriting `level29` or BuildSettings.

Legacy `client.native.buildScenes` is retained only for compatibility and rejects
cross-Mod build-index collisions. New packages must use `managedScenes`.

### Region

Native patches may declare `client.native.region`, for example `CN`. The pre-launch
launcher must pass `-region <value>` to `rf4_x64.exe`; otherwise the game can fail during
localization/startup even if the files themselves are correct.

### Restore

`Rf4.Ofcm.Cli native restore --game-dir <game>` restores the recorded originals. Restore
is intentionally explicit and must be run while the game is not running.

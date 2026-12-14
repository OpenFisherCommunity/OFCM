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
- `dependencies`: optional top-level array of OFCM asset IDs loaded first.

The SDK emits `properties.bundleName` from the Unity index (falling back to
`m_Name`) and `properties.cabNames` as comma-separated internal CAB names.
These apply to assets and streamed maps. Within each type of identity, matching
is case-insensitive. Reuse requires matching SHA-256 and Unity version, even
across different Mod directories. Re-export distinct bundles with unique names.
For declarative assets and maps, preflight reads the UnityFS directory directly
from the file once per path per content pass. Legacy packages inherit discovered
names. When a declared name disagrees with a readable identity, the package
fails validation before conflict resolution. This leaves the other owners usable.

The reader recognizes UnityFS 7/8 directories with plain or LZ4 compression.
For one serialized member it can also read the AssetBundle index in little-endian
v22 files targeting Unity 2022.3. It skips companion resource streams. Plain blocks
use unsigned sizes and only the ranges needed for metadata are read. Directory,
compressed block and metadata buffers are limited to 16 MiB each. Unsupported
layouts fall back to the identities available from the directory or declarations.
Managed registrations without file inspection use declared names. A successful
name check does not establish file integrity or guarantee rendering.

The SDK records Unity's dependency names
in `properties.bundleDependencies` for inspection. Only top-level `dependencies`
establish load order between Mod assets. Declare provider Mods in the manifest dependencies.

For external Unity references to the pinned original bait or lure archive,
set `properties.gameBundle` to `baits` or `lures` on all declarations of that
file. The file must have an independent bundle name and CAB. Preflight
reserves both original identities and rejects concurrent native writes to
a required archive. Runtime verifies the original on disk before first use
and resolves it before opening the dependent bundle. The field does not
accept a path, a custom digest or a list of arbitrary dependencies.

Each Mod owns its private files. Different authors can use the same `bundleFile` and
`assetPath`. Resolution uses the registered owner even when one Mod ID prefixes another.
Dependencies and file integrity are checked before sharing an already loaded bundle by
SHA-256. Distinct Unity bundles still need distinct internal identities. Before export, use
`python tools/bundle/ofcm_bundle.py name example.alpha models` to derive a stable name
and set it in the build pipeline. Renaming a file after export leaves its internal names unchanged.

The client validates the resource graph before invoking a Mod entrypoint: the declared bundle
file must exist inside the owning Mod, every asset `dependencies` ID must already resolve,
cycles are rejected, and item `assetIds`, fish `modelAssetIds`, map
`thumbnailAssetId` and map `dependencies` must resolve to registered assets.
A single-package check defers external references. The enabled-set check follows
Mod activation order and defers earlier managed providers to the live registry.
The `bundles` array in `validate --json` groups declarations by owner, file,
digest and Unity version. Empty name lists mean the identity could not be determined. A failed
graph removes all content owned by that Mod from the live registry.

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
- item: the resolved `systemId`

For new items, `systemId: "@float"` scopes the name to its owner. Client and server
resolve it to `ofcm_<first 16 lowercase hex digits of SHA-256 of the UTF-8 Mod ID>_float`.
Use 1–74 lowercase ASCII letters, digits or underscores after the @. The same rule
applies to `templateSystemId`. For example, `example.alpha` gets `ofcm_63321a3533541def_float`.
Use that resolved value in exported game resources and any other fields requiring a
literal system ID. Existing literal IDs retain their meaning. Changing a released ID
requires a save migration. Use a matching Client and Server Overlay for local names.

Numeric item IDs are not mod-owned identities. OFCM allocates them on the client against
the live catalog, sorts items by stable content ID, persists the result under
`<mods>/.ofcm/content/item-bindings.json`, and submits the effective `systemId -> numericId`
map to the server. Mod content files should omit `numericId`; explicit legacy values are
ignored by the injector and never establish ownership. Inactive numeric bindings stay
reserved. Only the same content ID can reclaim its saved number. A duplicate global name
fails registration, including names introduced by embedded gear items.

## Conflict Behavior

Run `validate <mods-dir> --json` with either CLI to inspect the planned item names and
conflict owners. Static preflight excludes every claimant of a conflicting declaration
and their dependents before Mod activation. The native planner blocks writes while
issues remain. Disabled Mods make no claims. Global file checks normalize separators,
case and redundant dot components. Registrations made by managed code are checked
when that code executes.


## Server Global Resource Overrides

`server.configWireDirectory` is a server-side global resource, not a per-player content entry.
At most one distinct resource fingerprint may be enabled across all server Mods.

- The directory must stay inside the owning Mod package.
- `index.json` must declare exactly nine `versions` and nine `types` entries.
- Every `type_1.bin` through `type_9.bin` must exist, match its declared byte length,
  and match both its SHA1 and the corresponding version entry.
- Multiple enabled Mods may declare byte-identical resource sets.
- Different declarations fail startup with an explicit `config_wire conflict`; load order
  never selects a winner.
- `RF4_CONFIG_WIRE_DIR` may override discovery for development. An invalid override is
  rejected loudly and falls back to the embedded OFCM baseline; it is never read partially.

The resource fingerprint covers `index.json`, every type file name, byte length, and SHA1.
Server Mod hashes include the declared resource directory so changing wire data changes the
published `serverHash`.

## Native Client Patches

Some RF4 assets, especially native Unity scene files, cannot be represented safely as a
standalone AssetBundle. Such mods declare a pre-launch native client patch under
`client.native`.

### File ownership

Native paths are global and case-insensitive. Only independently verified additive
QDPs can share a path. GameAssembly.dll must match the supported build. Place
code in the owning Mod and use its OFCM entrypoint. Native patches must include

- `path`: path relative to the game root;
- `source`: file path relative to the mod directory;
- `baseSha256`: expected original file hash (required when the target already exists);
- `targetSha256`: exact hash of the independently materialized target;
- `backup: true` for every existing target;
- a stable owner-scoped `id`.

The installer must stage and hash all sources before changing the game directory. It
must back up every existing target and record a transaction under
`<game>/.ofcm/native/state.json`. Applying a different transaction without restoring the
current one is rejected.

For shared files set "merge" to "unityfs-additive" and "mode" to "qdp".
The supported standalone 4.0.25034 catalogs use one pinned original each. The fish
bundle requires additive validation. Bait and lure deltas remain exclusive unless
every author opts in. Do not ship rebased game files or target another Mod's output.

The merger supports UnityFS v8, raw/LZ4, one little-endian v22 CAB followed by an
unchanged .resS. It checks the original objects, dependencies, preload ranges,
container paths and object IDs. Existing object changes, duplicate paths and
overlapping IDs stop preparation. It does not rewrite arbitrary Unity references.
Budget scratch space for all decoded donors, CABs, intermediate bundles, staging
and backups. Use native plan to test against a disposable original before publishing.

Prepare reconciles the enabled set against the original backup. A cached composition
requires matching contributor digests and an intact installation and backup.
Removing all contributors restores the original. The CLI and BepInEx plugin check
GameAssembly.dll independently. This is file integrity checking, not a sandbox.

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

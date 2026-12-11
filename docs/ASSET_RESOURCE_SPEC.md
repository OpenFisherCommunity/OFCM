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

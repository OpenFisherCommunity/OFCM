package store

import (
	"context"
	"fmt"
	"slices"
	"strings"
)

// Reserved outside the mod ID grammar. Stock content needs no invented
// install row or player mod. Its adapters still require an exact location.
const NativeOwner = "@ofcm/native"
const NativeCatalog = "game:4.0.25034"
const WholeWater = "water"

// Some species have no observed extrema. Their three ordered grade
// thresholds are sufficient for the native weight model.
const nativeWeightSQL = `((s.min_g>0 AND s.max_g>=s.min_g) OR
 (s.trophy_g>0 AND s.trophy_line_g>s.trophy_g AND s.super_trophy_line_g>s.trophy_line_g))`
const NativeWeightLookup = "SELECT EXISTS(SELECT 1 FROM species_weight s WHERE s.fish_key=? AND " + nativeWeightSQL + ")"

func nativeCatalog(ctx context.Context, db travelQuery, c *PlacementCatalog) error {
	rows, err := db.QueryContext(ctx, `
       SELECT alias,loc FROM loc_alias a
       WHERE alias LIKE 'level_%' AND loc<>''
         AND EXISTS(SELECT 1 FROM map_fish_roster r WHERE r.loc=a.alias)
         AND (SELECT COUNT(*) FROM loc_alias WHERE loc=a.loc)=1
       ORDER BY alias`)
	if err != nil {
		return err
	}
	maps := map[string]string{}
	for rows.Next() {
		var key, name string
		if err := rows.Scan(&key, &name); err != nil {
			rows.Close()
			return err
		}
		maps[key] = name
		c.Targets = append(c.Targets, nativeOutlet("fish", key, name, WholeWater, "整片水域", "zone"))
	}
	rows.Close()
	if err := rows.Err(); err != nil {
		return err
	}
	if len(maps) == 0 {
		return nil
	}

	rows, err = db.QueryContext(ctx, `
        SELECT a.alias,z.id,z.name
        FROM fish_zone z JOIN loc_alias a ON a.loc=z.loc
        WHERE z.enabled=1 AND z.mode='boost' ORDER BY a.alias,z.id`)
	if err != nil {
		return err
	}
	for rows.Next() {
		var key, name string
		var id int64
		if err := rows.Scan(&key, &id, &name); err != nil {
			rows.Close()
			return err
		}
		if maps[key] != "" {
			c.Targets = append(c.Targets, nativeOutlet("fish", key, maps[key], NativeZoneID(id), name, "zone"))
		}
	}
	rows.Close()
	if err := rows.Err(); err != nil {
		return err
	}

	stores, err := embeddedShopKindCatalog()
	if err != nil {
		return err
	}
	var ids []string
	for id, def := range stores.Stores {
		if maps[def.MapKey] != "" && nativeCounter(def, id) != "" {
			ids = append(ids, id)
		}
	}
	slices.Sort(ids)
	for _, id := range ids {
		def := stores.Stores[id]
		c.Targets = append(c.Targets, nativeOutlet("item", def.MapKey, maps[def.MapKey], id, id, nativeCounter(def, id)))
	}

	rows, err = db.QueryContext(ctx, `
        SELECT s.fish_key,COALESCE(MIN(w.fish_zh),s.fish_key)
        FROM species_weight s LEFT JOIN loc_wiki_fish w ON w.fish_key=s.fish_key
        WHERE `+nativeWeightSQL+`
          AND EXISTS(SELECT 1 FROM map_fish_roster r WHERE r.fish_key=s.fish_key)
        GROUP BY s.fish_key ORDER BY s.fish_key`)
	if err != nil {
		return err
	}
	defer rows.Close()
	for rows.Next() {
		a := Supply{Class: fishClass, Owner: NativeOwner, Hash: NativeCatalog, Kind: "fish", Tags: []string{}}
		if err := rows.Scan(&a.Key, &a.Name); err != nil {
			return err
		}
		a.ID = a.Key
		c.Sources = append(c.Sources, a)
	}
	return rows.Err()
}

func NativeZoneID(id int64) string { return fmt.Sprintf("zone:%d", id) }

func nativeCounter(def shopStoreDefinition, id string) string {
	if strings.HasPrefix(id, "craft_") {
		return ""
	}
	switch def.Kind {
	case 0:
		return "fishing"
	case 1:
		return "food"
	case 6:
		return "tools"
	}
	return ""
}

func nativeOutlet(kind, key, name, id, label, counter string) Outlet {
	return Outlet{Classes: outletClasses(counter, PlacementFilter{}), Tags: []string{},
		Kind: kind, Owner: NativeOwner, MapID: key, Hash: NativeCatalog, MapName: name, ID: id, Name: label}
}

// Existing aliases are canonical. Unmapped/ambiguous names never match.
// The common hot path (no links) avoids a static roster or zone scan.
func NativeFishLinks(ctx context.Context, db travelQuery, uid int64, statLoc string) ([]Placement, error) {
	if uid <= 0 || statLoc == "" {
		return nil, nil
	}
	rows, err := db.QueryContext(ctx, `
       SELECT DISTINCT p.map_id FROM ofcm_placement p
         JOIN loc_alias l ON l.alias=p.map_id AND l.loc=?
        WHERE p.owner=? AND p.kind='fish' AND p.enabled=1`, statLoc, NativeOwner)
	if err != nil {
		if isMissingOfcmTable(err) {
			return nil, nil
		}
		return nil, err
	}
	var level string
	for rows.Next() {
		if level != "" {
			rows.Close()
			return nil, nil
		}
		if err = rows.Scan(&level); err != nil {
			rows.Close()
			return nil, err
		}
	}
	rows.Close()
	if rows.Err() != nil || level == "" {
		return nil, rows.Err()
	}
	return ActivePlacements(ctx, db, uid, "fish", level, "")
}

func StockCounter(id string) (OfcmShopDefinition, bool) {
	cat, err := embeddedShopKindCatalog()
	if err != nil {
		return OfcmShopDefinition{}, false
	}
	def, ok := cat.Stores[id]
	if !ok || def.MapKey == "" || nativeCounter(def, id) == "" {
		return OfcmShopDefinition{}, false
	}
	return OfcmShopDefinition{NativeStoreID: id, ShopID: id, WaterMapID: def.MapKey, ModID: NativeOwner, ContentHash: NativeCatalog}, true
}

package store

import (
	"context"
	"database/sql"
	"encoding/json"
	"fmt"
	"strconv"
	"strings"
	"time"

	"rf4server/internal/ofcmcontent"
)

// Placement is an operator-owned link, never an extra permission in a package.
// Pins keep a replacement with the same local ID from silently receiving a link.
type Placement struct {
	ID         int64  `json:"id,omitempty"`
	Kind       string `json:"kind"`
	Provider   string `json:"provider"`
	SourceID   string `json:"sourceId"`
	SourceHash string `json:"sourceHash"`
	Owner      string `json:"owner"`
	MapID      string `json:"mapId"`
	MapHash    string `json:"mapHash"`
	Target     string `json:"target"`
	Key        string `json:"key"`
	Amount     int64  `json:"amount"`
	Enabled    bool   `json:"enabled"`
}

type Supply struct {
	Class string   `json:"class"`
	Tags  []string `json:"tags"`
	Kind  string   `json:"kind"`
	Owner string   `json:"owner"`
	ID    string   `json:"id"`
	Hash  string   `json:"hash"`
	Name  string   `json:"name"`
	Key   string   `json:"key"`
}

type Outlet struct {
	Classes []string `json:"classes"`
	Tags    []string `json:"tags"`
	Kind    string   `json:"kind"`
	Owner   string   `json:"owner"`
	MapID   string   `json:"mapId"`
	Hash    string   `json:"hash"`
	MapName string   `json:"mapName"`
	ID      string   `json:"id"`
	Name    string   `json:"name"`
}

type PlacementCatalog struct {
	Sources []Supply    `json:"sources"`
	Targets []Outlet    `json:"targets"`
	Links   []Placement `json:"links"`
}

const placementCols = `p.id,p.kind,p.provider,p.source_id,p.source_hash,p.owner,p.map_id,p.map_hash,p.target,p.symbol,p.amount,p.enabled`

func readLinks(rows *sql.Rows) ([]Placement, error) {
	defer rows.Close()
	links := []Placement{}
	for rows.Next() {
		var p Placement
		if err := rows.Scan(&p.ID, &p.Kind, &p.Provider, &p.SourceID, &p.SourceHash, &p.Owner, &p.MapID, &p.MapHash, &p.Target, &p.Key, &p.Amount, &p.Enabled); err != nil {
			return nil, err
		}
		links = append(links, p)
	}
	return links, rows.Err()
}

const catalogQuery = `
 SELECT d.mod_id,d.content_id,d.content_hash,d.kind,d.display_name,
        d.properties_json,d.data_json, COALESCE(f.fish_key,'')
 FROM ofcm_content_definition d
 JOIN ofcm_mod_install i ON i.mod_id=d.mod_id AND i.enabled=1
     AND COALESCE(NULLIF(i.contract_hash,''),i.server_hash)=d.content_hash
 LEFT JOIN ofcm_fish_definition f ON f.content_hash=d.content_hash AND f.mod_id=d.mod_id AND f.content_id=d.content_id
 WHERE (d.kind='fish' AND json_extract(d.properties_json,'$.exportFish')='true')
    OR (d.kind='item' AND json_extract(d.properties_json,'$.exportItem')='true'
        AND EXISTS (SELECT 1 FROM ofcm_item_definition x
          WHERE x.content_hash=d.content_hash AND x.item_id=json_extract(d.properties_json,'$.systemId')
            AND CAST(x.category AS TEXT)=json_extract(d.properties_json,'$.categoryId')
            AND NOT EXISTS (SELECT 1 FROM item_def stock WHERE stock.item_id=x.item_id)))
    OR (d.kind='map' AND json_extract(d.data_json,'$.travel.mode')='independent')
 ORDER BY d.mod_id,d.content_id`

func placementChoices(ctx context.Context, db travelQuery) (PlacementCatalog, error) {
	result := PlacementCatalog{Sources: []Supply{}, Targets: []Outlet{}, Links: []Placement{}}
	rows, err := db.QueryContext(ctx, catalogQuery)
	if err != nil {
		return result, err
	}
	defer rows.Close()
	for rows.Next() {
		var a Supply
		var props, data string
		if err := rows.Scan(&a.Owner, &a.ID, &a.Hash, &a.Kind, &a.Name, &props, &data, &a.Key); err != nil {
			return result, err
		}
		var meta struct{ SystemID, CategoryID, PlacementTags string }
		if json.Unmarshal([]byte(props), &meta) != nil {
			continue
		}
		var tags []string
		if meta.PlacementTags != "" {
			tags = strings.Split(meta.PlacementTags, ",")
		}
		a.Tags = normalizedTags(tags)
		switch a.Kind {
		case "fish":
			a.Class = fishClass
			if a.Key != "" {
				result.Sources = append(result.Sources, a)
			}
		case "item":
			category, err := strconv.Atoi(meta.CategoryID)
			typ, ok := listingClasses[category]
			if err != nil || !ok {
				continue
			}
			a.Class = typ.name
			a.Key = meta.SystemID
			if strings.HasPrefix(a.Key, a.Owner+".") || strings.HasPrefix(a.Key, ofcmcontent.LocalSystemPrefix(a.Owner)) {
				result.Sources = append(result.Sources, a)
			}
		case "map":
			var m struct {
				WaterRuntime struct {
					Zones []struct {
						ID, Title string
						Placement PlacementFilter
					}
					Services json.RawMessage
				}
				PointsOfInterest []struct {
					Kind, Interaction, DisplayName string
					Placement                      PlacementFilter
					Properties                     struct{ ShopID string }
				}
			}
			if json.Unmarshal([]byte(data), &m) != nil {
				continue
			}
			add := func(kind, id, label, counter string, filter PlacementFilter) {
				allow := outletClasses(counter, filter)
				labels := normalizedTags(filter.Tags)
				if len(allow) == 0 {
					return
				}
				if strings.TrimSpace(id) == "" {
					return
				}
				if label == "" {
					label = id
				}
				result.Targets = append(result.Targets, Outlet{allow, labels, kind, a.Owner, a.ID, a.Hash, a.Name, id, label})
			}
			for _, zone := range m.WaterRuntime.Zones {
				add("fish", zone.ID, zone.Title, "zone", zone.Placement)
			}
			if len(m.WaterRuntime.Services) > 0 {
				for _, point := range m.PointsOfInterest {
					if point.Kind == "shop" && point.Interaction != "zone" {
						add("item", point.Properties.ShopID, point.DisplayName, point.Interaction, point.Placement)
					}
				}
			}
		}
	}
	if err := rows.Err(); err != nil {
		return result, err
	}
	return result, nativeCatalog(ctx, db, &result)
}

func (d *DB) OfcmPlacements(ctx context.Context) (PlacementCatalog, error) {
	catalog, err := placementChoices(ctx, d.SQL)
	if err != nil {
		return catalog, err
	}
	rows, err := d.SQL.QueryContext(ctx, "SELECT "+placementCols+" FROM ofcm_placement p ORDER BY p.id")
	if err != nil {
		return catalog, err
	}
	catalog.Links, err = readLinks(rows)
	return catalog, err
}

// UpdateOfcmPlacement pins a verified export to exactly one existing target.
// The operator supplies content IDs. The system key is always resolved here.
func (d *DB) UpdateOfcmPlacement(ctx context.Context, p Placement, remove bool) error {
	tx, err := d.SQL.BeginTx(ctx, nil)
	if err != nil {
		return err
	}
	defer tx.Rollback()
	if p.ID > 0 {
		rows, err := tx.QueryContext(ctx, "SELECT "+placementCols+" FROM ofcm_placement p WHERE p.id=?", p.ID)
		if err != nil {
			return err
		}
		links, err := readLinks(rows)
		if err != nil {
			return err
		}
		if len(links) != 1 {
			return fmt.Errorf("placement_missing")
		}
		prior := links[0]
		if remove || !p.Enabled {
			query := "UPDATE ofcm_placement SET enabled=0 WHERE id=?"
			if remove {
				query = "DELETE FROM ofcm_placement WHERE id=?"
			}
			if _, err = tx.ExecContext(ctx, query, p.ID); err != nil {
				return err
			}
			return tx.Commit()
		}
		if p.Amount != 0 {
			prior.Amount = p.Amount
		}
		p = prior
		p.Enabled = true
	} else if remove || p.ID != 0 || !p.Enabled {
		return fmt.Errorf("invalid_placement")
	}
	if p.Amount < 1 || (p.Kind == "item" && p.Amount > 100000000) || (p.Kind == "fish" && p.Amount > 100) {
		return fmt.Errorf("invalid_placement_amount")
	}
	catalog, err := placementChoices(ctx, tx)
	if err != nil {
		return err
	}
	var src Supply
	for _, a := range catalog.Sources {
		if a.Kind == p.Kind && a.Owner == p.Provider && a.ID == p.SourceID && a.Hash == p.SourceHash {
			src = a
			break
		}
	}
	key := src.Key
	if key == "" || p.Key != "" && p.Key != key {
		return fmt.Errorf("placement_source_unavailable")
	}
	p.Key = key
	found := false
	for _, b := range catalog.Targets {
		if b.accepts(src) && b.Owner == p.Owner && b.MapID == p.MapID && b.Hash == p.MapHash && b.ID == p.Target {
			found = true
			break
		}
	}
	if !found {
		return fmt.Errorf("placement_target_unavailable")
	}

	var duplicate bool
	if p.Owner == NativeOwner {
		if p.Kind == "fish" {
			err = tx.QueryRowContext(ctx, `SELECT EXISTS(
			 SELECT 1 FROM map_fish_roster WHERE loc=? AND fish_key=?
			 UNION ALL SELECT 1 FROM loc_wiki_fish w JOIN loc_alias a ON w.loc=a.loc WHERE a.alias=? AND w.fish_key=?
			 UNION ALL SELECT 1 FROM loc_fish w JOIN loc_alias a ON w.loc=a.loc WHERE a.alias=? AND w.fish_key=? AND w.catches>0)`, p.MapID, p.Key, p.MapID, p.Key, p.MapID, p.Key).Scan(&duplicate)
		}
	} else if p.Kind == "fish" {
		// Explicit rosters and per-package wild populations take precedence.
		err = tx.QueryRowContext(ctx, `SELECT EXISTS(
         SELECT 1 FROM ofcm_map_fish_roster r JOIN ofcm_content_definition m
           ON m.content_id=? AND m.mod_id=? AND m.content_hash=?
             AND r.map_key=json_extract(m.properties_json,'$.serverLocationKey')
         JOIN ofcm_mod_install i ON i.mod_id=r.source_mod_id AND i.enabled=1
           AND COALESCE(NULLIF(i.contract_hash,''),i.server_hash)=r.content_hash
         WHERE r.fish_key=?)`, p.MapID, p.Owner, p.MapHash, p.Key).Scan(&duplicate)
	} else {
		err = tx.QueryRowContext(ctx, `SELECT NOT EXISTS(
          SELECT 1 FROM ofcm_content_definition d WHERE d.mod_id=? AND d.content_id=? AND d.content_hash=? AND d.kind='shop'
             AND json_extract(d.properties_json,'$.waterMapId')=?
             AND json_extract(d.properties_json,'$.nativeStoreId')=d.content_id
             AND NOT EXISTS(SELECT 1 FROM json_each(d.data_json,'$.items') a
                WHERE json_extract(a.value,'$.itemId')=?))`, p.Owner, p.Target, p.MapHash, p.MapID, p.Key).Scan(&duplicate)
	}
	if err != nil {
		return err
	}
	if duplicate {
		return fmt.Errorf("placement_would_override_content")
	}
	if err := checkPlacementRoom(ctx, tx, p); err != nil {
		return err
	}
	if p.ID > 0 {
		_, err = tx.ExecContext(ctx, "UPDATE ofcm_placement SET enabled=1,amount=? WHERE id=?", p.Amount, p.ID)
	} else {
		_, err = tx.ExecContext(ctx, `INSERT INTO ofcm_placement(kind,provider,source_id,source_hash,owner,map_id,map_hash,target,symbol,amount,enabled)
            VALUES(?,?,?,?,?,?,?,?,?,?,1)`, p.Kind, p.Provider, p.SourceID, p.SourceHash, p.Owner, p.MapID, p.MapHash, p.Target, p.Key, p.Amount)
	}
	if err != nil {
		return err
	}
	return tx.Commit()
}

// Reject overfull targets here. A new optional link must never make an
// otherwise playable map fail on entry. Count species once across zones.
func checkPlacementRoom(ctx context.Context, tx *sql.Tx, p Placement) error {
	var exists bool
	err := tx.QueryRowContext(ctx, `SELECT EXISTS(
  SELECT 1 FROM ofcm_placement WHERE owner=? AND map_id=? AND kind=?
    AND target=? AND symbol=? AND id<>?)`, p.Owner, p.MapID, p.Kind, p.Target, p.Key, p.ID).Scan(&exists)
	if err != nil {
		return err
	}
	if exists {
		return fmt.Errorf("placement_duplicate")
	}
	var count int
	if p.Kind == "fish" {
		err = tx.QueryRowContext(ctx, `SELECT COUNT(*) FROM (
    SELECT symbol FROM ofcm_placement WHERE owner=? AND map_id=? AND map_hash=? AND kind='fish' AND enabled=1
    UNION SELECT fish_key FROM ofcm_map_fish_roster r JOIN ofcm_content_definition m
      ON m.mod_id=? AND m.content_id=? AND m.content_hash=? AND r.map_key=json_extract(m.properties_json,'$.serverLocationKey')
      JOIN ofcm_mod_install i ON i.mod_id=r.source_mod_id AND i.enabled=1
          AND COALESCE(NULLIF(i.contract_hash,''),i.server_hash)=r.content_hash
    UNION SELECT fish_key FROM map_fish_roster WHERE loc=? AND ?=?
    UNION SELECT ?)`, p.Owner, p.MapID, p.MapHash, p.Owner, p.MapID, p.MapHash, p.MapID, p.Owner, NativeOwner, p.Key).Scan(&count)
	} else {
		err = tx.QueryRowContext(ctx, `SELECT 1+COUNT(*) FROM ofcm_placement
     WHERE owner=? AND map_id=? AND map_hash=? AND kind='item' AND target=? AND enabled=1 AND id<>?`,
			p.Owner, p.MapID, p.MapHash, p.Target, p.ID).Scan(&count)
	}
	if err != nil {
		return err
	}
	if count > 256 {
		return fmt.Errorf("placement_limit")
	}
	return nil
}

// Only links whose two pins are both installed and visible to this player.
// Bindings are aggregate hashes; an installed server revision is a distinct hash.
func ActivePlacements(ctx context.Context, db travelQuery, uid int64, kind, mapID, target string) ([]Placement, error) {
	rows, err := db.QueryContext(ctx, `WITH participants(mod_id,content_hash) AS (
    SELECT DISTINCT i.mod_id, COALESCE(NULLIF(i.contract_hash,''),i.server_hash)
      FROM gw_ofcm_binding b, json_each(b.mods_json) j
      JOIN ofcm_mod_install i ON i.mod_id=json_extract(j.value,'$.id') AND i.enabled=1
     WHERE b.userid=? AND b.accepted=1 AND b.expires_at>=?
       AND i.version=json_extract(j.value,'$.version')
       AND (i.contract_hash='' OR i.contract_hash=json_extract(j.value,'$.contractHash'))
       AND (i.expected_client_hash='' OR i.expected_client_hash=json_extract(j.value,'$.contentHash'))
	UNION ALL SELECT ?,?
	) SELECT `+placementCols+`
    FROM ofcm_placement p
    JOIN participants a ON a.mod_id=p.provider AND a.content_hash=p.source_hash
    JOIN participants m ON m.mod_id=p.owner AND m.content_hash=p.map_hash
    WHERE p.enabled=1 AND p.kind=? AND p.map_id=? AND (?='' OR p.target=?)
    ORDER BY p.id`, uid, float64(time.Now().Unix()), NativeOwner, NativeCatalog, kind, mapID, target, target)
	if err != nil {
		if isMissingOfcmTable(err) {
			return nil, nil
		}
		return nil, err
	}
	return readLinks(rows)
}

// PlacedOffers is shared by the native shelf, RPC and transaction-time check.
// Only a negotiated numeric item, with one unambiguous, matching owner, may
// leave this counter. The map's own goods are verified separately on entry.
func PlacedOffers(ctx context.Context, db travelQuery, uid int64, shop OfcmShopDefinition) ([]Placement, error) {
	if shop.WaterMapID == "" || shop.NativeStoreID != shop.ShopID {
		return nil, nil
	}
	links, err := ActivePlacements(ctx, db, uid, "item", shop.WaterMapID, shop.ShopID)
	if err != nil || len(links) == 0 {
		return nil, err
	}
	rows, err := db.QueryContext(ctx, `
        SELECT n.item_id,MIN(c.mod_id),MIN(c.content_id),i.category
        FROM ofcm_player_item_numeric n
        JOIN gw_ofcm_binding b ON b.userid=n.userid AND b.content_hash=n.content_hash
        JOIN ofcm_item_definition i ON i.content_hash=n.content_hash AND i.item_id=n.item_id
        JOIN ofcm_content_definition c ON c.content_hash=n.content_hash AND c.kind='item'
            AND json_extract(c.properties_json,'$.systemId')=n.item_id
        WHERE n.userid=? AND b.accepted=1 AND b.expires_at>=?
           AND json_extract(c.properties_json,'$.exportItem')='true'
           AND json_extract(c.properties_json,'$.categoryId')=CAST(i.category AS TEXT)
           AND EXISTS (SELECT 1 FROM ofcm_placement p JOIN ofcm_item_definition trusted
               ON trusted.content_hash=p.source_hash AND trusted.item_id=p.symbol AND trusted.category=i.category
               WHERE p.kind='item' AND p.enabled=1 AND p.provider=c.mod_id AND p.source_id=c.content_id
                 AND p.symbol=n.item_id AND p.owner=? AND p.map_id=? AND p.target=?)
           AND NOT EXISTS(SELECT 1 FROM item_def stock WHERE stock.item_id=n.item_id)
        GROUP BY n.item_id HAVING COUNT(*)=1`, uid, float64(time.Now().Unix()), shop.ModID, shop.WaterMapID, shop.ShopID)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	type supplier struct{ mod, id string }
	available := map[string]supplier{}
	for rows.Next() {
		var key string
		var a supplier
		var category int
		if err := rows.Scan(&key, &a.mod, &a.id, &category); err != nil {
			return nil, err
		}
		if _, ok := listingClasses[category]; ok {
			available[key] = a
		}
	}
	if err := rows.Err(); err != nil {
		return nil, err
	}
	selected := links[:0]
	for _, p := range links {
		if p.Owner == shop.ModID && p.MapHash == shop.ContentHash && available[p.Key] == (supplier{p.Provider, p.SourceID}) {
			selected = append(selected, p)
		}
	}
	return selected, nil
}

func VerifyPlacedOffer(ctx context.Context, tx *sql.Tx, uid int64, link Placement) bool {
	shop := OfcmShopDefinition{ShopID: link.Target, NativeStoreID: link.Target, WaterMapID: link.MapID, ModID: link.Owner, ContentHash: link.MapHash}
	grants, err := PlacedOffers(ctx, tx, uid, shop)
	if err != nil {
		return false
	}
	for _, grant := range grants {
		if grant == link {
			return true
		}
	}
	return false
}

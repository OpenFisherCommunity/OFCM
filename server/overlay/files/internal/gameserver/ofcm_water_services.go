package gameserver

import (
	"context"
	"database/sql"
	"encoding/json"
	"errors"
	"math"
	"rf4server/internal/ofcmcontent"
	"rf4server/internal/store"
	"strings"
)

type waterCounter struct {
	ID, Kind, Interaction string
	Properties            struct{ ShopID, MarketID, NativeShelf string }
}

type waterServices struct {
	nativeShelves          map[string]string
	Version, MarketPercent int
	PaperItemID            string
	TicketItemIDs          waterTicketPolicy
	shops                  map[string]string
	office, market         string
	station, level         string
	workshops              map[string]bool
}

// Omission means free driving. An explicit null must not silently enable it.
type waterTicketPolicy map[string]string

func (p *waterTicketPolicy) UnmarshalJSON(data []byte) error {
	var ids map[string]string
	if err := json.Unmarshal(data, &ids); err != nil || ids == nil {
		return errors.New("invalid_water_ticket_policy")
	}
	*p = ids
	return nil
}

func (p *waterServices) bind(points []waterCounter) error {
	if p.Version != 1 || p.MarketPercent < 1 || p.MarketPercent > 500 {
		return errors.New("invalid_water_services")
	}
	if p.TicketItemIDs != nil {
		if len(p.TicketItemIDs) == 0 {
			return errors.New("empty_water_ticket_policy")
		}
		for k, id := range p.TicketItemIDs {
			if (k != "atv" && k != "skiff") || strings.TrimSpace(id) == "" || id != strings.TrimSpace(id) {
				return errors.New("invalid_water_ticket_policy")
			}
		}
		if p.TicketItemIDs["atv"] == p.TicketItemIDs["skiff"] {
			return errors.New("duplicate_water_ticket")
		}
	}
	p.shops = make(map[string]string)
	p.nativeShelves = make(map[string]string)
	p.workshops = make(map[string]bool)
	p.office, p.market, p.station = "", "", ""
	piers := make(map[string]bool)
	for _, poi := range points {
		// Only allow the standard all-purpose native stores for their own
		// categories. The local counter is still bound and verified below.
		if shelf := poi.Properties.NativeShelf; shelf != "" {
			want := map[string]string{"fishing": "fishing_store_01", "food": "food_store_02", "tools": "tool_store_01"}[poi.Interaction]
			if poi.Kind != "shop" || shelf != want || p.nativeShelves[shelf] != "" {
				return errors.New("invalid_water_native_shelf")
			}
			p.nativeShelves[shelf] = poi.Properties.ShopID
		}
		switch poi.Kind {
		case "shop":
			id := poi.Properties.ShopID
			if strings.TrimSpace(id) == "" || p.shops[id] != "" && !(poi.Interaction == "boatstation" && p.station == id) {
				return errors.New("invalid_water_shop")
			}
			switch poi.Interaction {
			case "administration":
				if p.office != "" {
					return errors.New("duplicate_water_office")
				}
				p.office = id
			case "boatstation":
				// Separate pier triggers share one catalog. The office remains
				// the stable owner of old and new paid rental receipts.
				if len(p.TicketItemIDs) == 0 || p.station != "" && p.station != id ||
					strings.TrimSpace(poi.ID) == "" || piers[poi.ID] || poi.Properties.MarketID != "" {
					return errors.New("invalid_water_boatstation")
				}
				p.station, piers[poi.ID] = id, true
			case "fishing", "food", "tools":
			default:
				return errors.New("invalid_water_counter")
			}
			p.shops[id] = poi.Interaction
		case "workshop":
			if poi.Interaction != "repair" || strings.TrimSpace(poi.ID) == "" || strings.Contains(poi.ID, "/") ||
				poi.Properties.ShopID != "" || poi.Properties.MarketID != "" || p.workshops[poi.ID] {
				return errors.New("invalid_water_workshop")
			}
			p.workshops[poi.ID] = true
		case "market":
			if p.market != "" || poi.Interaction != "fishmarket" || strings.TrimSpace(poi.Properties.MarketID) == "" {
				return errors.New("invalid_water_market")
			}
			p.market = poi.Properties.MarketID
		}
	}
	if (p.PaperItemID != "") != (p.office != "") || len(p.TicketItemIDs) > 0 && p.office == "" {
		return errors.New("water_paper_needs_office")
	}
	return nil
}

// Older packages sold their tickets together with the paper chart.
func (p *waterServices) ticketShop() string {
	if p.station != "" {
		return p.station
	}
	return p.office
}

func (p *waterServices) ticketKind(id string) string {
	for kind, ticket := range p.TicketItemIDs {
		if ticket == id {
			return kind
		}
	}
	return ""
}

func (v ofcmVisit) services() *waterServices {
	if v.Water == nil {
		return nil
	}
	return v.Water.Services
}

const waterWorkshopPrefix = "ofcm.workshop/"

// List (21/1) and diagnostics (21/2) do not require an ID on the wire.
// Both quote and payment carry the counter key. Never replay these keys on
// the host lake or on a different visit. Caller holds the session visitMu.
func (v ofcmVisit) permitsWorkshop(id string, identified bool) bool {
	if p := v.services(); p != nil {
		if !identified {
			return len(p.workshops) > 0
		}
		prefix := waterWorkshopPrefix + v.ID + "/"
		return strings.HasPrefix(id, prefix) && p.workshops[strings.TrimPrefix(id, prefix)]
	}
	return !strings.HasPrefix(id, waterWorkshopPrefix)
}

func (sess *Session) waterWorkshopEnabled(ctx context.Context, id string, identified bool) bool {
	if sess.checkOfcmVisit(ctx) != nil {
		return false
	}
	return sess.ofcmVisit().permitsWorkshop(id, identified)
}

func (p *waterServices) price(entry *store.KeepnetEntry, now float64, location string) int64 {
	cents := marketPriceCentsForMap(entry, now, location)
	if p == nil {
		return cents
	}
	return int64(math.Max(1, math.Round(float64(cents)*float64(p.MarketPercent)/100)))
}

func (sess *Session) waterMarket(ctx context.Context) (string, *waterServices, error) {
	if err := sess.checkOfcmVisit(ctx); err != nil {
		return "", nil, err
	}
	v := sess.ofcmVisit()
	if p := v.services(); p != nil {
		if p.market == "" {
			return "", nil, errors.New("market_unavailable")
		}
		return v.Key, p, nil
	}
	return sess.Srv.currentLevel(sess.Userid), nil, nil
}

func (s *Server) verifyWaterServices(ctx context.Context, uid int64, m store.OfcmContentMatch, p *waterServices, level string) error {
	if p == nil {
		return nil
	}
	if len(p.shops) == 0 {
		return nil
	}
	var paper string
	if p.PaperItemID != "" {
		var err error
		paper, err = ofcmcontent.ResolveSystemID(m.ModID, p.PaperItemID)
		if err != nil {
			return err
		}
		p.PaperItemID = paper
	}
	goods, err := s.DB.OfcmCounterItems(ctx, uid, m.ModID)
	if err != nil {
		return err
	}
	if len(goods) == 0 {
		return errWaterCatalogPending
	}
	p.level = level
	for kind, value := range p.TicketItemIDs {
		key, err := ofcmcontent.ResolveSystemID(m.ModID, value)
		item, found := goods[key]
		if err != nil || !found || !validWaterTicket(item, level) {
			return errors.New("invalid_water_ticket_binding")
		}
		p.TicketItemIDs[kind] = key
	}
	if len(p.TicketItemIDs) == 2 && p.TicketItemIDs["atv"] == p.TicketItemIDs["skiff"] {
		return errors.New("duplicate_water_ticket")
	}
	for id := range p.shops {
		shop, ok, err := s.DB.ResolveOfcmShop(ctx, uid, id)
		if err != nil || !ok || shop.ShopID != id || shop.NativeStoreID != id || !strings.HasPrefix(id, m.ModID+".") ||
			shop.WaterMapID != m.ContentID || shop.ModID != m.ModID || shop.ContentHash != m.ContentHash {
			return errors.New("invalid_water_shop_binding")
		}
		var doc struct {
			Items []struct {
				ID, ItemID, Currency string
				Silver, Gold         int64
				Stock                *int64
			}
		}
		if json.Unmarshal([]byte(shop.DataJSON), &doc) != nil || len(doc.Items) == 0 {
			return errors.New("empty_water_shop")
		}
		seen := make(map[string]bool, len(doc.Items))
		for _, row := range doc.Items {
			key, err := ofcmcontent.ResolveSystemID(m.ModID, row.ItemID)
			item, bound := goods[key]
			if err != nil || row.ID != row.ItemID || !bound || seen[key] || row.Currency != "silver" ||
				p.shops[id] == "food" && item.Category != 26 ||
				p.shops[id] == "tools" && (item.Category != 41 && item.Category != 42) ||
				row.Silver <= 0 || row.Gold != 0 || row.Stock != nil && *row.Stock <= 0 ||
				(!strings.HasPrefix(key, m.ModID+".") && !strings.HasPrefix(key, ofcmcontent.LocalSystemPrefix(m.ModID))) {
				return errors.New("invalid_water_listing")
			}
			seen[key] = true
			ticket := p.ticketKind(key) != ""
			if ticket && id != p.ticketShop() || !ticket && id == p.station {
				return errors.New("invalid_water_station_offer")
			}
			if (key == paper) != (item.Category == 40) || key == paper &&
				(id != p.office || item.Location != level || item.ConfigLocation != level) {
				return errors.New("invalid_water_paper_binding")
			}
		}
		if id == p.ticketShop() {
			for _, ticket := range p.TicketItemIDs {
				if !seen[ticket] {
					return errors.New("missing_water_ticket_offer")
				}
			}
		}
		if id == p.office && !seen[paper] {
			return errors.New("missing_water_paper_offer")
		}
	}
	return nil
}

// All callers hold visitMu until the operation has completed. The native
// purchase and the mod RPC have the same scope and duplicate-purchase check.
func (v ofcmVisit) acceptsShop(shop store.OfcmShopDefinition, requested string) bool {
	p := v.services()
	if p == nil {
		return shop.WaterMapID == ""
	}
	// An installed mod cannot shadow a native shelf with its own shop.
	if counter := p.nativeShelves[requested]; counter != "" {
		return shop.ShopID == "" && shop.ModID == "" && p.shops[counter] != ""
	}
	return shop.WaterMapID == v.ID && shop.ContentHash == v.Hash && shop.ModID == v.Mod &&
		requested == shop.ShopID && p.shops[shop.ShopID] != ""
}

func (sess *Session) checkWaterShop(ctx context.Context, id string) (*waterServices, error) {
	if err := sess.checkOfcmVisit(ctx); err != nil {
		return nil, err
	}
	v := sess.ofcmVisit()
	shop, _, err := sess.Srv.DB.ResolveOfcmShop(ctx, sess.Userid, id)
	if err != nil {
		return nil, err
	}
	if !v.acceptsShop(shop, id) {
		return nil, errors.New("shop_outside_water")
	}
	return v.services(), nil
}

// The list may be stale by the time the player clicks. Use the same ownership
// predicate for both projections and re-check it inside the purchase transaction.
type paperReader interface {
	QueryRowContext(context.Context, string, ...any) *sql.Row
}

func (p *waterServices) ownedPaper(ctx context.Context, db paperReader, uid int64, id string) (string, error) {
	if p == nil || p.office == "" || p.office != id {
		return "", nil
	}
	var owned bool
	if err := db.QueryRowContext(ctx, "SELECT EXISTS (SELECT 1 FROM item WHERE uid=? AND item_id=? AND qty>0)", uid, p.PaperItemID).Scan(&owned); err != nil {
		return "", err
	}
	if owned {
		return p.PaperItemID, nil
	}
	return "", nil
}

func (p *waterServices) checkPurchase(ctx context.Context, tx *sql.Tx, uid int64, shopID, itemID string, qty int64) error {
	if p == nil {
		return nil
	}
	if p.ticketKind(itemID) != "" {
		if shopID != p.ticketShop() || qty != 1 {
			return errors.New("invalid_water_ticket_purchase")
		}
		return nil
	}
	if p.station != "" && shopID == p.station {
		return errors.New("invalid_water_station_offer")
	}
	if itemID != p.PaperItemID {
		return nil
	}
	if shopID != p.office || qty != 1 {
		return errors.New("invalid_paper_purchase")
	}
	owned, err := p.ownedPaper(ctx, tx, uid, shopID)
	if err != nil {
		return err
	}
	if owned != "" {
		return errors.New("paper_already_owned")
	}
	return nil
}

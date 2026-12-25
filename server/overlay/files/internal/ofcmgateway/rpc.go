package ofcmgateway

import (
	"context"
	"encoding/json"
	"fmt"
	"log/slog"
	"net/http"
	"strings"
	"sync"
	"time"

	"rf4server/internal/config"
	"rf4server/internal/ofcmcontent"
	"rf4server/internal/ofcmmod"
	"rf4server/internal/store"
)

type RPCContext struct {
	objectPackage ofcmmod.Package
	UserID        int64
	Binding       ofcmcontent.Binding
	Request       ofcmcontent.RPCRequest
	Publish       func(ofcmcontent.RPCEvent)
}

const eventHistoryLimit = 256

type eventHub struct {
	mu          sync.RWMutex
	subscribers map[int64]map[chan ofcmcontent.RPCEvent]struct{}
	history     map[int64][]ofcmcontent.RPCEvent
}

func newEventHub() *eventHub {
	return &eventHub{
		subscribers: map[int64]map[chan ofcmcontent.RPCEvent]struct{}{},
		history:     map[int64][]ofcmcontent.RPCEvent{},
	}
}

func (h *eventHub) subscribe(userID int64, lastEventID string) (chan ofcmcontent.RPCEvent, []ofcmcontent.RPCEvent) {
	channel := make(chan ofcmcontent.RPCEvent, eventHistoryLimit+32)
	h.mu.Lock()
	if h.subscribers[userID] == nil {
		h.subscribers[userID] = map[chan ofcmcontent.RPCEvent]struct{}{}
	}
	h.subscribers[userID][channel] = struct{}{}
	var replay []ofcmcontent.RPCEvent
	if lastEventID != "" {
		history := h.history[userID]
		start := 0
		found := false
		for index := range history {
			if history[index].EventID == lastEventID {
				start = index + 1
				found = true
				break
			}
		}
		if !found {
			start = 0
		}
		if start < len(history) {
			replay = append([]ofcmcontent.RPCEvent(nil), history[start:]...)
		}
	}
	h.mu.Unlock()
	return channel, replay
}

func (h *eventHub) unsubscribe(userID int64, channel chan ofcmcontent.RPCEvent) {
	h.mu.Lock()
	if subscribers := h.subscribers[userID]; subscribers != nil {
		delete(subscribers, channel)
		if len(subscribers) == 0 {
			delete(h.subscribers, userID)
		}
	}
	h.mu.Unlock()
	close(channel)
}

func (h *eventHub) publish(userID int64, event ofcmcontent.RPCEvent) {
	h.mu.Lock()
	history := append(h.history[userID], event)
	if len(history) > eventHistoryLimit {
		history = append([]ofcmcontent.RPCEvent(nil), history[len(history)-eventHistoryLimit:]...)
	}
	h.history[userID] = history
	for channel := range h.subscribers[userID] {
		select {
		case channel <- event:
		default:
		}
	}
	h.mu.Unlock()
}

func (h *eventHub) subscriberIDs() []int64 {
	h.mu.RLock()
	defer h.mu.RUnlock()
	ids := make([]int64, 0, len(h.subscribers))
	for userID := range h.subscribers {
		ids = append(ids, userID)
	}
	return ids
}

func (h *eventHub) publishAll(event ofcmcontent.RPCEvent) {
	h.mu.Lock()
	for userID, subscribers := range h.subscribers {
		history := append(h.history[userID], event)
		if len(history) > eventHistoryLimit {
			history = append([]ofcmcontent.RPCEvent(nil), history[len(history)-eventHistoryLimit:]...)
		}
		h.history[userID] = history
		for channel := range subscribers {
			select {
			case channel <- event:
			default:
			}
		}
	}
	h.mu.Unlock()
}

type RPCHandler func(context.Context, RPCContext, json.RawMessage) (json.RawMessage, error)

type rpcMethod struct {
	capability string
	handler    RPCHandler
}

type rpcRateWindow struct {
	start time.Time
	count int
}

type rpcRateLimiter struct {
	mu      sync.Mutex
	windows map[int64]rpcRateWindow
}

func (l *rpcRateLimiter) allow(userID int64, limit int) bool {
	now := time.Now()
	l.mu.Lock()
	defer l.mu.Unlock()
	window := l.windows[userID]
	if window.start.IsZero() || now.Sub(window.start) >= time.Minute {
		window = rpcRateWindow{start: now}
	}
	if window.count >= limit {
		l.windows[userID] = window
		return false
	}
	window.count++
	l.windows[userID] = window
	return true
}

type RPCForwarder func(context.Context, int64, ofcmcontent.RPCRequest) (ofcmcontent.RPCResponse, error)

type RPCService struct {
	cfg              config.OFCM
	db               *Persistence
	tokens           TokenStore
	log              *slog.Logger
	mu               sync.RWMutex
	methods          map[string]rpcMethod
	limiter          rpcRateLimiter
	events           *eventHub
	forwarder        RPCForwarder
	renewMu          sync.Mutex
	lastBindingRenew map[int64]time.Time
}

func newRPCService(cfg config.OFCM, db *Persistence, tokens TokenStore, log *slog.Logger) *RPCService {
	service := &RPCService{
		cfg: cfg, db: db, tokens: tokens, log: log,
		methods:          map[string]rpcMethod{},
		limiter:          rpcRateLimiter{windows: map[int64]rpcRateWindow{}},
		events:           newEventHub(),
		lastBindingRenew: map[int64]time.Time{},
	}
	service.Register("ofcm.ping", "", func(_ context.Context, _ RPCContext, _ json.RawMessage) (json.RawMessage, error) {
		return json.RawMessage(`{"pong":true}`), nil
	})
	service.Register("ofcm.object.act", objectCapability, service.actOnObject)
	service.Register(ofcmcontent.StateGetMethod, ofcmcontent.CapabilityStateRead,
		func(ctx context.Context, rpcCtx RPCContext, _ json.RawMessage) (json.RawMessage, error) {
			modID := strings.TrimSpace(rpcCtx.Request.ModID)
			if modID == "" {
				return nil, fmt.Errorf("modId is required")
			}
			snapshot, _, err := service.db.GetPlayerModState(ctx, rpcCtx.UserID, modID)
			if err != nil {
				return nil, err
			}
			return json.Marshal(snapshot)
		})
	service.Register(ofcmcontent.StateSetMethod, ofcmcontent.CapabilityStateWrite,
		func(ctx context.Context, rpcCtx RPCContext, value json.RawMessage) (json.RawMessage, error) {
			if rpcCtx.Publish == nil {
				return nil, fmt.Errorf("event publisher unavailable")
			}
			modID := strings.TrimSpace(rpcCtx.Request.ModID)
			if modID == "" {
				return nil, fmt.Errorf("modId is required")
			}
			var request ofcmcontent.ModStateSetRequest
			if err := json.Unmarshal(value, &request); err != nil {
				return nil, fmt.Errorf("invalid_state_payload")
			}
			snapshot, err := service.db.SetPlayerModState(
				ctx, rpcCtx.UserID, modID, request.ExpectedRevision, request.State)
			if err != nil {
				return nil, err
			}
			eventPayload, err := json.Marshal(snapshot)
			if err != nil {
				return nil, err
			}
			rpcCtx.Publish(ofcmcontent.RPCEvent{
				ModID:   modID,
				Event:   ofcmcontent.StateSnapshotEvent,
				Payload: eventPayload,
			})
			return eventPayload, nil
		})
	service.Register("ofcm.hook.status", "hook.install", func(ctx context.Context, rpcCtx RPCContext, value json.RawMessage) (json.RawMessage, error) {
		modID := strings.TrimSpace(rpcCtx.Request.ModID)
		if modID == "" {
			return nil, fmt.Errorf("modId is required")
		}
		var request struct {
			Hooks []struct {
				ID      string `json:"id"`
				State   string `json:"state"`
				Detail  string `json:"detail"`
				Address string `json:"address"`
			} `json:"hooks"`
		}
		if err := json.Unmarshal(value, &request); err != nil || len(request.Hooks) == 0 || len(request.Hooks) > 128 {
			return nil, fmt.Errorf("invalid_hook_status_payload")
		}
		allowedStates := map[string]bool{
			"resolved": true, "installed": true, "removed": true, "failed": true, "unknown": true,
		}
		seen := make(map[string]struct{}, len(request.Hooks))
		statuses := make([]HookStatusUpdate, 0, len(request.Hooks))
		for _, hook := range request.Hooks {
			hook.ID = strings.TrimSpace(hook.ID)
			hook.State = strings.ToLower(strings.TrimSpace(hook.State))
			hook.Detail = strings.TrimSpace(hook.Detail)
			hook.Address = strings.TrimSpace(hook.Address)
			if hook.ID == "" || len(hook.ID) > 128 || !allowedStates[hook.State] || len(hook.Detail) > 1024 || len(hook.Address) > 64 {
				return nil, fmt.Errorf("invalid_hook_status_entry")
			}
			if _, ok := seen[hook.ID]; ok {
				return nil, fmt.Errorf("duplicate_hook_status:%s", hook.ID)
			}
			seen[hook.ID] = struct{}{}
			statuses = append(statuses, HookStatusUpdate{
				HookID: hook.ID, State: hook.State, Detail: hook.Detail, Address: hook.Address,
			})
		}
		if err := service.db.SaveHookStatuses(ctx, rpcCtx.UserID, modID, statuses); err != nil {
			return nil, err
		}
		return json.Marshal(map[string]any{"ok": true, "saved": len(statuses)})
	})
	service.Register("ofcm.map.teleport", "content.maps", func(ctx context.Context, rpcCtx RPCContext, value json.RawMessage) (json.RawMessage, error) {
		if rpcCtx.Publish == nil {
			return nil, fmt.Errorf("event publisher unavailable")
		}
		var payload struct {
			MapID string `json:"mapId"`
			Spot  *int64 `json:"spot"`
			Visit string `json:"visit"`
		}
		if err := json.Unmarshal(value, &payload); err != nil || strings.TrimSpace(payload.MapID) == "" {
			return nil, fmt.Errorf("mapId is required")
		}
		content, found, err := service.db.db.ResolveOfcmContent(ctx, rpcCtx.UserID, payload.MapID, "map")
		if err != nil || !found {
			return nil, fmt.Errorf("map_not_found")
		}
		if rpcCtx.Request.ModID != "" && !strings.EqualFold(rpcCtx.Request.ModID, content.ModID) {
			return nil, fmt.Errorf("content_mod_mismatch")
		}
		// 带 spot 的 payload 走服务端权威传送（免旅费落位）；gateway 侧先做
		// 归属校验，再经隧道转发给 gameserver 执行。无 spot 保持场景切换回显。
		var travel struct {
			Mode string `json:"travelMode"`
		}
		_ = json.Unmarshal([]byte(content.PropertiesJSON), &travel)
		if travel.Mode == "additive" || travel.Mode == "independent" || payload.Visit != "" {
			// An omitted spot used to publish a destructive scene replacement.
			if (travel.Mode != "additive" && travel.Mode != "independent") || payload.Spot == nil || *payload.Spot != 0 || rpcCtx.Request.ModID == "" ||
				(payload.Visit != "enter" && payload.Visit != "leave" && payload.Visit != "status" &&
					!(travel.Mode == "independent" && (payload.Visit == "drive" || payload.Visit == "renew" || payload.Visit == "park"))) {
				return nil, fmt.Errorf("invalid_visit_request")
			}
		}
		// TeleportAsync sends just mapId. Only an installed travel route may
		// supply a default spot. Scene-only declarations retain their echo.
		if payload.Spot == nil {
			dest, registered, err := store.OfcmMapDestination(ctx, service.db.db.SQL, rpcCtx.UserID, content.MapLocationKey())
			if err != nil {
				return nil, err
			}
			if registered {
				if dest.MapID != content.ContentID || dest.ModID != content.ModID {
					return nil, fmt.Errorf("content_mod_mismatch")
				}
				payload.Spot = &dest.DefaultSpot
				rpcCtx.Request.Payload, err = json.Marshal(payload)
				if err != nil {
					return nil, err
				}
			}
		}
		if payload.Spot != nil {
			service.mu.RLock()
			forwarder := service.forwarder
			service.mu.RUnlock()
			if forwarder == nil {
				return nil, fmt.Errorf("ofcm_forwarder_unavailable")
			}
			response, err := forwarder(ctx, rpcCtx.UserID, rpcCtx.Request)
			if err != nil {
				return nil, err
			}
			if !response.OK {
				if response.Error == "" {
					response.Error = "teleport_failed"
				}
				return nil, fmt.Errorf("%s", response.Error)
			}
			if len(response.Result) == 0 {
				response.Result = json.RawMessage(`{}`)
			}
			// An additive visit has its own acknowledgement. Sending the normal
			// teleport event would unload the active game scene a second time.
			if payload.Visit != "" {
				return response.Result, nil
			}
			eventPayload, err := json.Marshal(struct {
				MapID      string          `json:"mapId"`
				Spot       *int64          `json:"spot,omitempty"`
				Teleported bool            `json:"teleported"`
				Result     json.RawMessage `json:"result,omitempty"`
			}{
				MapID: payload.MapID, Spot: payload.Spot, Teleported: true, Result: response.Result,
			})
			if err != nil {
				return nil, err
			}
			rpcCtx.Publish(ofcmcontent.RPCEvent{ModID: rpcCtx.Request.ModID, Event: "ofcm.map.teleport", Payload: eventPayload})
			return response.Result, nil
		}
		rpcCtx.Publish(ofcmcontent.RPCEvent{ModID: rpcCtx.Request.ModID, Event: "ofcm.map.teleport", Payload: value})
		return json.RawMessage(`{"queued":true}`), nil
	})
	// A client's shop model can contain a shared cache instead of the current
	// 22/1 response. Resolve the same player-scoped shelf as hStoreList here.
	service.Register("ofcm.shop.shelf", "content.items", func(ctx context.Context, rpcCtx RPCContext, value json.RawMessage) (json.RawMessage, error) {
		q, err := store.ParseOfcmShelf(value)
		if err != nil {
			return nil, err
		}
		service.mu.RLock()
		forward := service.forwarder
		service.mu.RUnlock()
		if forward != nil {
			response, err := forward(ctx, rpcCtx.UserID, rpcCtx.Request)
			if err != nil {
				return nil, err
			}
			if !response.OK {
				return nil, fmt.Errorf("shelf_lookup_failed: %s", response.Error)
			}
			return response.Result, nil
		}
		// Standalone gateways can serve ordinary shelves only. Never infer a
		// player's active visit from their persistent (home) location.
		shop, _, err := service.db.db.ResolveOfcmShop(ctx, rpcCtx.UserID, q.StoreID)
		if err != nil || shop.WaterMapID != "" {
			return nil, fmt.Errorf("shop_session_unavailable")
		}
		return service.db.db.OfcmShelfPrices(ctx, rpcCtx.UserID, q)
	})
	service.Register("ofcm.shop.open", "content.items", func(ctx context.Context, rpcCtx RPCContext, value json.RawMessage) (json.RawMessage, error) {
		if rpcCtx.Publish == nil {
			return nil, fmt.Errorf("event publisher unavailable")
		}
		var payload struct {
			ShopID string `json:"shopId"`
		}
		if err := json.Unmarshal(value, &payload); err != nil || strings.TrimSpace(payload.ShopID) == "" {
			return nil, fmt.Errorf("shopId is required")
		}
		shop, found, lookupErr := service.db.db.ResolveOfcmShop(ctx, rpcCtx.UserID, payload.ShopID)
		if lookupErr != nil {
			return nil, fmt.Errorf("shop_lookup_failed")
		}
		if !found {
			return nil, fmt.Errorf("shop_not_found")
		}
		if rpcCtx.Request.ModID != "" && !strings.EqualFold(rpcCtx.Request.ModID, shop.ModID) {
			return nil, fmt.Errorf("content_mod_mismatch")
		}
		// A lookup identifies a catalog, not the player's current water.
		service.mu.RLock()
		forward := service.forwarder
		service.mu.RUnlock()
		if forward != nil {
			request := rpcCtx.Request
			request.Payload = value
			response, err := forward(ctx, rpcCtx.UserID, request)
			if err != nil {
				return nil, err
			}
			if !response.OK {
				return nil, fmt.Errorf("shop_open_denied: %s", response.Error)
			}
		} else if shop.WaterMapID != "" {
			return nil, fmt.Errorf("shop_session_unavailable")
		}
		eventPayload, err := json.Marshal(struct {
			ShopID      string          `json:"shopId"`
			DisplayName string          `json:"displayName,omitempty"`
			Data        json.RawMessage `json:"data,omitempty"`
		}{
			ShopID: shop.ShopID, DisplayName: shop.DisplayName, Data: normalizedJSONObject(shop.DataJSON),
		})
		if err != nil {
			return nil, err
		}
		rpcCtx.Publish(ofcmcontent.RPCEvent{ModID: rpcCtx.Request.ModID, Event: "ofcm.shop.open", Payload: eventPayload})
		return json.RawMessage(`{"queued":true}`), nil
	})
	handlePlace := func(event string) RPCHandler {
		return func(ctx context.Context, rpcCtx RPCContext, value json.RawMessage) (json.RawMessage, error) {
			if rpcCtx.Publish == nil {
				return nil, fmt.Errorf("event publisher unavailable")
			}
			var payload struct {
				MapID string `json:"mapId"`
				POIID string `json:"poiId"`
				Page  int    `json:"page"`
			}
			if err := json.Unmarshal(value, &payload); err != nil || strings.TrimSpace(payload.MapID) == "" || strings.TrimSpace(payload.POIID) == "" {
				return nil, fmt.Errorf("mapId and poiId are required")
			}
			poi, found := service.db.GetPOI(ctx, rpcCtx.UserID, payload.MapID, payload.POIID)
			if !found {
				return nil, fmt.Errorf("poi_not_found")
			}
			if rpcCtx.Request.ModID != "" && !strings.EqualFold(rpcCtx.Request.ModID, poi.ModID) {
				return nil, fmt.Errorf("content_mod_mismatch")
			}
			if poi.Kind == "shop" || poi.Kind == "npc" {
				var options struct {
					ShopID string `json:"shopId"`
					OnMap  bool   `json:"onMap"`
				}
				if err := json.Unmarshal(normalizedJSONObject(poi.PropertiesJSON), &options); err != nil {
					return nil, fmt.Errorf("invalid_poi_properties")
				}
				if options.OnMap || options.ShopID != "" {
					loc, err := service.db.db.GetPlayerLocation(ctx, rpcCtx.UserID)
					if err != nil || loc == nil {
						return nil, fmt.Errorf("poi_location_unavailable")
					}
					dest, ok, err := store.OfcmMapDestination(ctx, service.db.db.SQL, rpcCtx.UserID, loc.LevelKey)
					if err != nil {
						return nil, err
					}
					if !ok || dest.MapID != poi.MapID || dest.ModID != poi.ModID || dest.SceneName != loc.Scene {
						return nil, fmt.Errorf("poi_wrong_location")
					}
				}
				if event == "ofcm.map.poi.interact" && poi.Kind == "shop" && options.ShopID != "" {
					return service.openMapShop(ctx, rpcCtx, poi, options.ShopID, payload.Page)
				}
			}
			eventPayload, err := json.Marshal(struct {
				MapID       string          `json:"mapId"`
				POIID       string          `json:"poiId"`
				Kind        string          `json:"kind,omitempty"`
				Interaction string          `json:"interaction,omitempty"`
				Properties  json.RawMessage `json:"properties,omitempty"`
			}{
				MapID: poi.MapID, POIID: poi.POIID, Kind: poi.Kind, Interaction: poi.Interaction,
				Properties: normalizedJSONObject(poi.PropertiesJSON),
			})
			if err != nil {
				return nil, err
			}
			rpcCtx.Publish(ofcmcontent.RPCEvent{ModID: rpcCtx.Request.ModID, Event: event, Payload: eventPayload})
			return json.RawMessage(`{"queued":true}`), nil
		}
	}
	for _, event := range []string{"ofcm.interaction.prompt", "ofcm.map.poi.interact"} {
		service.Register(event, "content.maps", handlePlace(event))
	}

	service.Register("ofcm.chat.send", "chat.commands", func(ctx context.Context, rpcCtx RPCContext, value json.RawMessage) (json.RawMessage, error) {
		var payload struct {
			Channel string `json:"channel"`
			Message string `json:"message"`
		}
		if err := json.Unmarshal(value, &payload); err != nil {
			return nil, fmt.Errorf("invalid_chat_payload")
		}
		payload.Channel = strings.TrimSpace(payload.Channel)
		payload.Message = strings.TrimSpace(payload.Message)
		if payload.Channel == "" {
			payload.Channel = "global"
		}
		if payload.Message == "" || len(payload.Message) > 1024 || len(payload.Channel) > 64 {
			return nil, fmt.Errorf("invalid_chat_message")
		}
		eventPayload, err := json.Marshal(struct {
			Channel string `json:"channel"`
			Message string `json:"message"`
			Sender  int64  `json:"sender"`
		}{Channel: payload.Channel, Message: payload.Message, Sender: rpcCtx.UserID})
		if err != nil {
			return nil, err
		}
		service.PublishForMod(ctx, rpcCtx.Request.ModID, ofcmcontent.RPCEvent{
			ModID: rpcCtx.Request.ModID, Event: "ofcm.chat.message", Payload: eventPayload,
		})
		return json.RawMessage(`{"queued":true}`), nil
	})

	service.Register("ofcm.shop.buy", "content.items", func(ctx context.Context, rpcCtx RPCContext, _ json.RawMessage) (json.RawMessage, error) {
		service.mu.RLock()
		forwarder := service.forwarder
		service.mu.RUnlock()
		if forwarder == nil {
			return nil, fmt.Errorf("shop purchase service unavailable")
		}
		response, err := forwarder(ctx, rpcCtx.UserID, rpcCtx.Request)
		if err != nil {
			return nil, err
		}
		if !response.OK {
			if response.Error == "" {
				response.Error = "shop_purchase_failed"
			}
			return nil, fmt.Errorf("%s", response.Error)
		}
		if len(response.Result) == 0 {
			return json.RawMessage(`{}`), nil
		}
		return response.Result, nil
	})

	service.Register("ofcm.items.grant", "items.grant", func(ctx context.Context, rpcCtx RPCContext, _ json.RawMessage) (json.RawMessage, error) {
		service.mu.RLock()
		forwarder := service.forwarder
		service.mu.RUnlock()
		if forwarder == nil {
			return nil, fmt.Errorf("item grant service unavailable")
		}
		response, err := forwarder(ctx, rpcCtx.UserID, rpcCtx.Request)
		if err != nil {
			return nil, err
		}
		if !response.OK {
			if response.Error == "" {
				response.Error = "item_grant_failed"
			}
			return nil, fmt.Errorf("%s", response.Error)
		}
		if len(response.Result) == 0 {
			return json.RawMessage(`{}`), nil
		}
		return response.Result, nil
	})

	return service
}

func normalizedJSONObject(value string) json.RawMessage {
	value = strings.TrimSpace(value)
	if value == "" || !json.Valid([]byte(value)) {
		return nil
	}
	if len(value) == 0 || value[0] != '{' {
		return nil
	}
	return json.RawMessage(value)
}

func (s *RPCService) SetForwarder(forwarder RPCForwarder) {
	s.mu.Lock()
	s.forwarder = forwarder
	s.mu.Unlock()
}

func (s *RPCService) Register(method, capability string, handler RPCHandler) {
	method = strings.TrimSpace(method)
	if method == "" || handler == nil {
		return
	}
	s.mu.Lock()
	s.methods[method] = rpcMethod{capability: strings.TrimSpace(capability), handler: handler}
	s.mu.Unlock()
}

func (s *RPCService) Publish(userID int64, event ofcmcontent.RPCEvent) {
	if s == nil || s.events == nil {
		return
	}
	if event.EventID == "" {
		event.EventID = fmt.Sprintf("%d", time.Now().UnixNano())
	}
	if event.ServerTime == 0 {
		event.ServerTime = time.Now().Unix()
	}
	s.events.publish(userID, event)
}

func (s *RPCService) PublishAll(event ofcmcontent.RPCEvent) {
	if s == nil || s.events == nil {
		return
	}
	if event.EventID == "" {
		event.EventID = fmt.Sprintf("%d", time.Now().UnixNano())
	}
	if event.ServerTime == 0 {
		event.ServerTime = time.Now().Unix()
	}
	s.events.publishAll(event)
}

// PublishForMod fans an event out only to players that may see this Mod's
// content. Global Mods reach every subscriber; player-scoped Mods require an
// accepted binding containing the Mod ID.
func (s *RPCService) PublishForMod(ctx context.Context, modID string, event ofcmcontent.RPCEvent) {
	if s == nil || s.events == nil || strings.TrimSpace(modID) == "" {
		return
	}
	scope, err := s.db.ModScope(ctx, modID)
	if err == nil && scope == "global" {
		s.PublishAll(event)
		return
	}
	for _, userID := range s.events.subscriberIDs() {
		bound, bindErr := s.db.UserBoundToMod(ctx, userID, modID)
		if bindErr == nil && bound {
			s.Publish(userID, event)
		}
	}
}

func (s *RPCService) handleEvents(w http.ResponseWriter, r *http.Request) {
	if r.Method != http.MethodGet {
		w.Header().Set("Allow", http.MethodGet)
		writeOfcmJSON(w, http.StatusMethodNotAllowed, map[string]any{"error": "method_not_allowed"})
		return
	}
	token, ok := bearerToken(r.Header.Get("Authorization"))
	if !ok {
		writeOfcmJSON(w, http.StatusUnauthorized, map[string]any{"error": "missing_bearer_token"})
		return
	}
	info, found, err := s.tokens.LookupToken(r.Context(), token)
	if err != nil || !found || info.Userid <= 0 {
		writeOfcmJSON(w, http.StatusUnauthorized, map[string]any{"error": "invalid_token"})
		return
	}
	binding, found, err := s.db.LookupOfcmBinding(r.Context(), info.Userid)
	if err != nil || !found || !binding.Accepted {
		writeOfcmJSON(w, http.StatusForbidden, map[string]any{"error": "ofcm_handshake_required"})
		return
	}
	flusher, ok := w.(http.Flusher)
	if !ok {
		writeOfcmJSON(w, http.StatusInternalServerError, map[string]any{"error": "streaming_unavailable"})
		return
	}
	w.Header().Set("Content-Type", "text/event-stream")
	w.Header().Set("Cache-Control", "no-cache")
	w.Header().Set("Connection", "keep-alive")
	w.WriteHeader(http.StatusOK)
	channel, replay := s.events.subscribe(info.Userid, r.Header.Get("Last-Event-ID"))
	defer s.events.unsubscribe(info.Userid, channel)
	_, _ = fmt.Fprint(w, "event: ready\ndata: {}\n\n")
	for _, event := range replay {
		writeOfcmSSEEvent(w, event)
	}
	flusher.Flush()
	ticker := time.NewTicker(15 * time.Second)
	defer ticker.Stop()
	for {
		select {
		case <-r.Context().Done():
			return
		case event := <-channel:
			writeOfcmSSEEvent(w, event)
			flusher.Flush()
		case <-ticker.C:
			s.maybeRenewBinding(r.Context(), info.Userid)
			_, _ = fmt.Fprint(w, ": heartbeat\n\n")
			flusher.Flush()
		}
	}
}

// maybeRenewBinding 按用户内存节流（每分钟最多一次尝试）调用滑动续期，避免热路径重复下发 SQL。
func (s *RPCService) maybeRenewBinding(ctx context.Context, userID int64) {
	now := time.Now()
	s.renewMu.Lock()
	if last, ok := s.lastBindingRenew[userID]; ok && now.Sub(last) < time.Minute {
		s.renewMu.Unlock()
		return
	}
	s.lastBindingRenew[userID] = now
	s.renewMu.Unlock()
	if _, err := s.db.RenewOfcmBindingIfNeeded(ctx, userID, ofcmHandshakeTTL(s.cfg)); err != nil {
		s.log.Warn("OFCM 绑定续期失败", "userid", userID, "err", err)
	}
}

func writeOfcmSSEEvent(w http.ResponseWriter, event ofcmcontent.RPCEvent) {
	data, err := json.Marshal(event)
	if err != nil {
		return
	}
	if event.EventID != "" {
		_, _ = fmt.Fprintf(w, "id: %s\n", event.EventID)
	}
	_, _ = fmt.Fprintf(w, "event: ofcm\ndata: %s\n\n", data)
}

func (s *RPCService) dispatch(w http.ResponseWriter, r *http.Request, objects map[string]ofcmmod.Package) {
	if r.Method != http.MethodPost {
		w.Header().Set("Allow", http.MethodPost)
		writeOfcmJSON(w, http.StatusMethodNotAllowed, ofcmcontent.RPCResponse{OK: false, Error: "method_not_allowed"})
		return
	}
	token, ok := bearerToken(r.Header.Get("Authorization"))
	if !ok {
		writeOfcmJSON(w, http.StatusUnauthorized, ofcmcontent.RPCResponse{OK: false, Error: "missing_bearer_token"})
		return
	}
	info, found, err := s.tokens.LookupToken(r.Context(), token)
	if err != nil || !found || info.Userid <= 0 {
		writeOfcmJSON(w, http.StatusUnauthorized, ofcmcontent.RPCResponse{OK: false, Error: "invalid_token"})
		return
	}
	r.Body = http.MaxBytesReader(w, r.Body, ofcmMaxBody(s.cfg))
	defer r.Body.Close()
	var request ofcmcontent.RPCRequest
	decoder := json.NewDecoder(r.Body)
	decoder.DisallowUnknownFields()
	if err := decoder.Decode(&request); err != nil {
		writeOfcmJSON(w, http.StatusBadRequest, ofcmcontent.RPCResponse{OK: false, Error: "invalid_json"})
		return
	}
	if err := requireJSONEOF(decoder); err != nil {
		writeOfcmJSON(w, http.StatusBadRequest, ofcmcontent.RPCResponse{OK: false, Error: "invalid_json"})
		return
	}
	if request.APIVersion != ofcmcontent.APIVersion || strings.TrimSpace(request.Method) == "" ||
		len(request.RequestID) > 128 {
		writeOfcmJSON(w, http.StatusBadRequest, ofcmcontent.RPCResponse{
			RequestID: request.RequestID, OK: false, Error: "invalid_rpc_request",
		})
		return
	}
	binding, found, err := s.db.LookupOfcmBinding(r.Context(), info.Userid)
	if err != nil || !found || !binding.Accepted {
		writeOfcmJSON(w, http.StatusForbidden, ofcmcontent.RPCResponse{
			RequestID: request.RequestID, OK: false, Error: "ofcm_handshake_required",
		})
		return
	}
	if strings.HasPrefix(strings.TrimSpace(request.ModID), objectStatePrefix) {
		writeOfcmJSON(w, http.StatusForbidden, ofcmcontent.RPCResponse{
			RequestID: request.RequestID, OK: false, Error: "reserved_state_key",
		})
		return
	}
	if request.ModID != "" && !bindingHasMod(binding, request.ModID) {
		scope, scopeErr := s.db.ModScope(r.Context(), request.ModID)
		if scopeErr != nil || scope != "global" {
			writeOfcmJSON(w, http.StatusForbidden, ofcmcontent.RPCResponse{
				RequestID: request.RequestID, OK: false, Error: "mod_not_bound",
			})
			return
		}
	}
	s.mu.RLock()
	method, exists := s.methods[request.Method]
	forwarder := s.forwarder
	s.mu.RUnlock()
	if exists && method.capability != "" && !bindingHasCapability(binding, method.capability) {
		writeOfcmJSON(w, http.StatusForbidden, ofcmcontent.RPCResponse{
			RequestID: request.RequestID, OK: false, Error: "capability_denied:" + method.capability,
		})
		return
	}
	if !exists && (forwarder == nil ||
		(!bindingHasCapability(binding, "rpc.handle") && !isBuiltinForwardedRPC(request.Method))) {
		errorText := "method_not_found"
		status := http.StatusNotFound
		if forwarder != nil {
			errorText = "capability_denied:rpc.handle"
			status = http.StatusForbidden
		}
		writeOfcmJSON(w, status, ofcmcontent.RPCResponse{
			RequestID: request.RequestID, OK: false, Error: errorText,
		})
		return
	}
	if !s.limiter.allow(info.Userid, s.cfg.RPCRequestsPerMinute) {
		w.Header().Set("Retry-After", "60")
		writeOfcmJSON(w, http.StatusTooManyRequests, ofcmcontent.RPCResponse{
			RequestID: request.RequestID, OK: false, Error: "rate_limited",
		})
		return
	}
	// 只在通过限流及前置校验后尝试滑动续期，避免被判 rate_limited 或注定失败的请求下发 0 行 UPDATE。
	s.maybeRenewBinding(r.Context(), info.Userid)
	timeout := time.Duration(s.cfg.RPCTimeoutSeconds) * time.Second
	ctx, cancel := context.WithTimeout(r.Context(), timeout)
	defer cancel()
	payload := request.Payload
	if len(payload) == 0 {
		payload = json.RawMessage("{}")
	}
	if !exists {
		forwarded, forwardErr := forwarder(ctx, info.Userid, request)
		if forwardErr != nil {
			writeOfcmJSON(w, http.StatusOK, ofcmcontent.RPCResponse{
				RequestID: request.RequestID, OK: false, Error: forwardErr.Error(),
			})
			return
		}
		writeOfcmJSON(w, http.StatusOK, forwarded)
		return
	}
	result, err := callRPCHandler(ctx, method.handler, RPCContext{
		UserID: info.Userid, Binding: binding, Request: request,
		objectPackage: objects[request.ModID],
		Publish: func(event ofcmcontent.RPCEvent) {
			if event.ModID == "" {
				event.ModID = request.ModID
			}
			s.Publish(info.Userid, event)
		},
	}, payload)
	if err != nil {
		writeOfcmJSON(w, http.StatusOK, ofcmcontent.RPCResponse{
			RequestID: request.RequestID, OK: false, Error: err.Error(),
		})
		return
	}
	if len(result) == 0 {
		result = json.RawMessage("{}")
	}
	writeOfcmJSON(w, http.StatusOK, ofcmcontent.RPCResponse{
		RequestID: request.RequestID, OK: true, Result: result,
	})
}

func isBuiltinForwardedRPC(method string) bool {
	switch strings.ToLower(strings.TrimSpace(method)) {
	case "ofcm.shop.buy", "ofcm.items.grant", "ofcm.map.teleport", "ofcm.fishing.snapshot":
		return true
	default:
		return false
	}
}

func callRPCHandler(ctx context.Context, handler RPCHandler, rpcCtx RPCContext, payload json.RawMessage) (result json.RawMessage, err error) {
	defer func() {
		if recovered := recover(); recovered != nil {
			err = fmt.Errorf("rpc handler panic: %v", recovered)
		}
	}()
	return handler(ctx, rpcCtx, payload)
}

func bindingHasMod(binding ofcmcontent.Binding, modID string) bool {
	for _, mod := range binding.Mods {
		if strings.EqualFold(mod.ID, modID) {
			return true
		}
	}
	return false
}

func bindingHasCapability(binding ofcmcontent.Binding, capability string) bool {
	for _, value := range binding.Capabilities {
		if value == capability {
			return true
		}
	}
	return false
}

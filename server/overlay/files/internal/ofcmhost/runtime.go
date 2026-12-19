package ofcmhost

import (
	"context"
	"encoding/base64"
	"encoding/json"
	"fmt"
	"log/slog"
	"strings"
	"sync"
	"time"

	"rf4server/internal/gameserver"
	"rf4server/internal/ofcmgameserver"
	"rf4server/internal/ofcmplugin"
	"rf4server/internal/store"
	"rf4server/internal/tunnel"
)

type actionExecutor interface {
	ExecuteServerAction(context.Context, string, string, json.RawMessage) error
}

type Runtime struct {
	actions  actionExecutor
	server   *gameserver.Server
	sidecars []Sidecar
	log      *slog.Logger

	ctx    context.Context
	cancel context.CancelFunc
	gate   sync.Mutex
	tasks  sync.WaitGroup
}

type ofcmRequestPayload struct {
	UserID     int64  `json:"userId"`
	Command    string `json:"command"`
	BodyBase64 string `json:"bodyBase64"`
}

type publishEventPayload struct {
	UserID  int64           `json:"userId"`
	Event   string          `json:"event"`
	Payload json.RawMessage `json:"payload,omitempty"`
}

type timerPayload struct {
	DelayMS int64           `json:"delayMs"`
	Event   string          `json:"event"`
	Payload json.RawMessage `json:"payload,omitempty"`
}

func NewRuntime(parent context.Context, server *gameserver.Server, sidecars []Sidecar, log *slog.Logger) *Runtime {
	ctx, cancel := context.WithCancel(parent)
	return &Runtime{
		server: server, sidecars: sidecars, log: log, ctx: ctx, cancel: cancel,
		actions: ofcmgameserver.NewExecutor(server),
	}
}

// begin serializes admission with Close. A running action can submit a timer,
// but a late callback can never add work once Close has started waiting.
func (r *Runtime) begin() bool {
	r.gate.Lock()
	defer r.gate.Unlock()
	if r.ctx.Err() != nil {
		return false
	}
	r.tasks.Add(1)
	return true
}

// Close cancels pending work and drains it before the host releases the
// sidecar processes and database. It is safe to call more than once.
func (r *Runtime) Close() {
	r.gate.Lock()
	r.cancel()
	r.gate.Unlock()
	r.tasks.Wait()
}

func (r *Runtime) OnSessionOpened(info gameserver.SessionInfo) {
	contentHash := ""
	if info.Metadata != nil {
		contentHash = info.Metadata.ContentHash
	}
	r.dispatch("session.opened", map[string]any{
		"userId": info.UserID, "sessionId": info.SessionID, "contentHash": contentHash,
	})
}

func (r *Runtime) OnSessionClosed(info gameserver.SessionInfo) {
	r.dispatch("session.closed", map[string]any{"userId": info.UserID, "sessionId": info.SessionID})
}

func requestPayload(req gameserver.RequestInfo) ofcmRequestPayload {
	return ofcmRequestPayload{UserID: req.UserID, Command: req.Command, BodyBase64: base64.StdEncoding.EncodeToString(req.Body)}
}

func (r *Runtime) AfterRequest(req gameserver.RequestInfo) {
	r.dispatch("request", requestPayload(req))
}

func (r *Runtime) BeforeRequest(req gameserver.RequestInfo) gameserver.RequestDecision {
	var decision gameserver.RequestDecision
	if r == nil || len(r.sidecars) == 0 {
		return decision
	}
	switch req.Command {
	case "1/12", "1/13", "1/14":
	default:
		return decision
	}
	if !r.begin() {
		return gameserver.RequestDecision{Reject: true, Reason: "OFCM runtime stopped"}
	}
	defer r.tasks.Done()
	var payload []byte
	for _, sidecar := range r.sidecars {
		if !sidecar.HasCapability("map.preflight") {
			continue
		}
		if payload == nil {
			payload, _ = json.Marshal(requestPayload(req))
		}
		ctx, cancel := context.WithTimeout(r.ctx, 1500*time.Millisecond)
		result, err := sidecar.Host.Dispatch(ctx, ofcmplugin.Event{Name: "request.preflight", Payload: payload})
		cancel()
		if err != nil {
			return gameserver.RequestDecision{Reject: true, Reason: "OFCM sidecar preflight unavailable"}
		}
		for _, action := range result.Actions {
			switch strings.ToLower(strings.TrimSpace(action.Type)) {
			case "denyrequest":
				var deny struct {
					Reason string `json:"reason"`
				}
				_ = json.Unmarshal(action.Payload, &deny)
				reason := strings.TrimSpace(deny.Reason)
				if reason == "" {
					reason = "OFCM Mod 拒绝该地图请求"
				}
				return gameserver.RequestDecision{Reject: true, Reason: reason}
			case "overriderequest":
				var override struct {
					BodyBase64 string `json:"bodyBase64"`
				}
				if json.Unmarshal(action.Payload, &override) == nil {
					replacement, err := base64.StdEncoding.DecodeString(override.BodyBase64)
					if err == nil && len(replacement) > 0 {
						decision.Body = replacement
					}
				}
			}
		}
	}
	return decision
}

func (r *Runtime) ExecuteRPC(ctx context.Context, request tunnel.RPCRequest) (json.RawMessage, error) {
	if r == nil {
		return nil, fmt.Errorf("no OFCM sidecar available")
	}
	if !r.begin() {
		return nil, r.ctx.Err()
	}
	defer r.tasks.Done()
	ctx, cancel := context.WithCancel(ctx)
	stop := context.AfterFunc(r.ctx, cancel)
	defer func() { stop(); cancel() }()
	if err := ctx.Err(); err != nil {
		return nil, err
	}
	if r.server != nil && strings.EqualFold(strings.TrimSpace(request.Method), "ofcm.fishing.snapshot") {
		states, err := r.server.DB.LoadFishingStates(ctx, request.UserID)
		if err != nil {
			return nil, err
		}
		snapshot := buildFishingSnapshot(states, time.Now())
		return json.Marshal(snapshot)
	}
	if r.server != nil && strings.EqualFold(strings.TrimSpace(request.Method), "ofcm.shop.open") {
		var value struct {
			ShopID string `json:"shopId"`
		}
		if err := json.Unmarshal(request.Payload, &value); err != nil {
			return nil, fmt.Errorf("invalid_shop")
		}
		if err := r.server.CheckOfcmShopOpen(ctx, request.UserID, value.ShopID); err != nil {
			return nil, err
		}
		return json.RawMessage(`{"allowed":true}`), nil
	}
	if r.server != nil && strings.EqualFold(strings.TrimSpace(request.Method), "ofcm.shop.shelf") {
		return r.server.ReadOfcmShopShelf(ctx, request.UserID, request.Payload)
	}
	if r.server != nil && strings.EqualFold(strings.TrimSpace(request.Method), "ofcm.shop.buy") {
		var value struct {
			ShopID   string `json:"shopId"`
			ItemID   string `json:"itemId"`
			Quantity int64  `json:"quantity"`
		}
		if err := json.Unmarshal(request.Payload, &value); err != nil {
			return nil, fmt.Errorf("invalid shop purchase payload")
		}
		if value.Quantity == 0 {
			value.Quantity = 1
		}
		result, err := r.server.PurchaseOfcmShopItemOnce(
			ctx, request.UserID, request.ID, request.ModID, value.ShopID, value.ItemID, value.Quantity)
		if err != nil {
			return nil, err
		}
		encoded, err := json.Marshal(result)
		return encoded, err
	}
	if r.server != nil && strings.EqualFold(strings.TrimSpace(request.Method), "ofcm.items.grant") {
		requestedModID := strings.TrimSpace(request.ModID)
		if requestedModID == "" {
			return nil, fmt.Errorf("item grant requires a Mod ID")
		}
		var value struct {
			ItemID    string `json:"itemId"`
			Container string `json:"container"`
			Count     int64  `json:"count"`
		}
		if err := json.Unmarshal(request.Payload, &value); err != nil {
			return nil, fmt.Errorf("invalid item grant payload")
		}
		value.ItemID = strings.TrimSpace(value.ItemID)
		value.Container = strings.TrimSpace(value.Container)
		if value.ItemID == "" {
			return nil, fmt.Errorf("item grant requires itemId")
		}
		if value.Container == "" {
			value.Container = "backpack"
		}
		if value.Container != "backpack" {
			return nil, fmt.Errorf("item grant container must be backpack")
		}
		if value.Count == 0 {
			value.Count = 1
		}
		if value.Count < 1 || value.Count > 10 {
			return nil, fmt.Errorf("item grant count must be between 1 and 10")
		}
		content, found, err := r.server.DB.ResolveOfcmContent(ctx, request.UserID, value.ItemID, "item")
		if err != nil {
			return nil, err
		}
		if !found {
			return nil, fmt.Errorf("item_not_found")
		}
		if !strings.EqualFold(strings.TrimSpace(content.ModID), requestedModID) {
			return nil, fmt.Errorf("item_content_mod_mismatch")
		}
		if err := r.server.GrantModItem(ctx, request.UserID, value.ItemID, value.Container, value.Count); err != nil {
			return nil, err
		}
		if r.log != nil {
			r.log.Info("OFCM 授权物品发放", "mod", requestedModID, "user", request.UserID,
				"item", value.ItemID, "count", value.Count)
		}
		return json.Marshal(struct {
			Granted bool   `json:"granted"`
			ItemID  string `json:"itemId"`
			Count   int64  `json:"count"`
		}{Granted: true, ItemID: value.ItemID, Count: value.Count})
	}
	if r.server != nil && strings.EqualFold(strings.TrimSpace(request.Method), "ofcm.map.teleport") {
		// gateway 只在 payload 携带 spot 时转发；这里执行服务端权威传送（免旅费）。
		var value struct {
			MapID   string `json:"mapId"`
			Spot    int64  `json:"spot"`
			Visit   string `json:"visit"`
			Vehicle string `json:"vehicle"`
		}
		if err := json.Unmarshal(request.Payload, &value); err != nil ||
			strings.TrimSpace(value.MapID) == "" || value.Spot < 0 {
			return nil, fmt.Errorf("teleport requires mapId and a non-negative spot")
		}
		content, found, err := r.server.DB.ResolveOfcmContent(ctx, request.UserID, value.MapID, "map")
		if err != nil {
			return nil, err
		}
		if !found {
			return nil, fmt.Errorf("map_not_found")
		}
		if request.ModID != "" && !strings.EqualFold(strings.TrimSpace(request.ModID), content.ModID) {
			return nil, fmt.Errorf("content_mod_mismatch")
		}
		var properties struct {
			MapKey     string `json:"mapKey"`
			SceneName  string `json:"sceneName"`
			TravelMode string `json:"travelMode"`
		}
		_ = json.Unmarshal([]byte(content.PropertiesJSON), &properties)
		if properties.TravelMode == "additive" || properties.TravelMode == "independent" || value.Visit != "" {
			if request.ModID == "" || value.Spot != 0 {
				return nil, fmt.Errorf("invalid_visit_owner_or_spot")
			}
			result, err := r.server.VisitOfcmMap(ctx, request.UserID, content, value.Visit, value.Vehicle)
			if err != nil {
				return nil, err
			}
			return json.Marshal(result)
		}
		levelKey := content.MapLocationKey()
		result, err := r.server.TeleportOfcmMap(ctx, request.UserID, levelKey, value.Spot, content.ModID, content.ContentID)
		if err != nil {
			return nil, err
		}
		if r.log != nil {
			r.log.Info("OFCM 权威传送", "mod", request.ModID, "user", request.UserID,
				"level", result.Level, "spot", result.Spot)
		}
		return json.Marshal(result)
	}
	if len(r.sidecars) == 0 {
		return nil, fmt.Errorf("no OFCM sidecar available")
	}
	for _, sidecar := range r.sidecars {
		if !strings.EqualFold(sidecar.ModID, request.ModID) {
			continue
		}
		if !sidecar.HasCapability("rpc.handle") {
			return nil, fmt.Errorf("sidecar lacks rpc.handle capability")
		}
		payload, err := json.Marshal(request)
		if err != nil {
			return nil, err
		}
		result, err := sidecar.Host.Dispatch(ctx, ofcmplugin.Event{Name: "rpc", Payload: payload})
		if err != nil {
			return nil, err
		}
		r.executeActions(ctx, sidecar, "rpc", result.Actions)
		if err := ctx.Err(); err != nil {
			return nil, err
		}
		if len(result.Result) == 0 {
			return json.RawMessage("{}"), nil
		}
		return result.Result, nil
	}
	return nil, fmt.Errorf("sidecar not found: %s", request.ModID)
}

type fishingSnapshot struct {
	At   int64                `json:"at"`
	Rods []fishingRodSnapshot `json:"rods"`
}

type fishingRodSnapshot struct {
	Slot     int     `json:"slot"`
	State    string  `json:"state"`
	GearGUID string  `json:"gear,omitempty"`
	FishGUID string  `json:"fish,omitempty"`
	Species  string  `json:"species,omitempty"`
	Grade    int64   `json:"grade,omitempty"`
	WeightG  int64   `json:"weight_g,omitempty"`
	LengthM  float64 `json:"length_m,omitempty"`
	DepthCM  int64   `json:"depth_cm,omitempty"`
	Stamina  float64 `json:"stamina"`
}

func buildFishingSnapshot(states []*store.FishingState, now time.Time) fishingSnapshot {
	result := fishingSnapshot{At: now.Unix(), Rods: make([]fishingRodSnapshot, 0, len(states))}
	for index, state := range states {
		if index >= 3 {
			break
		}
		rod := fishingRodSnapshot{Slot: index + 1, GearGUID: state.GearGUID, Stamina: -1}
		switch {
		case state.Hooked && !state.Resolved:
			rod.State = "fighting"
		case state.CastActive && !state.Resolved:
			rod.State = "waiting"
		case state.Resolved:
			rod.State = "done"
		default:
			rod.State = "idle"
		}
		if state.Pending != nil {
			rod.FishGUID = state.Pending.FishGUID
			rod.Species = state.Pending.Species
			rod.Grade = state.Pending.Grade
			rod.WeightG = state.Pending.WeightG
			rod.LengthM = state.Pending.LengthM
			rod.DepthCM = state.DepthCM
		}
		result.Rods = append(result.Rods, rod)
	}
	return result
}

func (r *Runtime) dispatch(name string, payload any) {
	if r == nil || r.server == nil || len(r.sidecars) == 0 {
		return
	}
	raw, err := json.Marshal(payload)
	if err != nil {
		return
	}
	for _, sidecar := range r.sidecars {
		if !r.begin() {
			return
		}
		go func() {
			defer r.tasks.Done()
			r.sendEvent(sidecar, ofcmplugin.Event{Name: name, Payload: raw})
		}()
	}
}

// The sidecar response has its own deadline. Each authorized action receives
// its original independent budget, bounded by the runtime lifetime.
func (r *Runtime) sendEvent(sidecar Sidecar, event ofcmplugin.Event) {
	ctx, cancel := context.WithTimeout(r.ctx, 2*time.Second)
	result, err := sidecar.Host.Dispatch(ctx, event)
	cancel()
	if err != nil {
		if r.log != nil && r.ctx.Err() == nil {
			r.log.Warn("OFCM sidecar event 失败", "mod", sidecar.ModID, "event", event.Name, "err", err)
		}
		return
	}
	r.executeActions(r.ctx, sidecar, event.Name, result.Actions)
}

func (r *Runtime) executeActions(ctx context.Context, sidecar Sidecar, eventName string, actions []ofcmplugin.Action) {
	for _, action := range actions {
		if ctx.Err() != nil {
			return
		}
		actionType := strings.ToLower(strings.TrimSpace(action.Type))
		if actionType == "publishevent" {
			if err := r.publishEventContext(ctx, sidecar, action); err != nil && r.log != nil {
				r.log.Warn("OFCM sidecar publishEvent 失败", "mod", sidecar.ModID, "err", err)
			}
			continue
		}
		if actionType == "scheduletimer" {
			r.scheduleTimer(sidecar, action)
			continue
		}
		required := actionCapability(actionType)
		if required == "" || !sidecar.HasCapability(required) {
			if r.log != nil {
				r.log.Warn("OFCM sidecar action 无能力授权", "mod", sidecar.ModID, "event", eventName,
					"action", action.Type, "capability", required)
			}
			continue
		}
		actionCtx, cancel := context.WithTimeout(ctx, 5*time.Second)
		err := r.actions.ExecuteServerAction(actionCtx, sidecar.ModID, action.Type, action.Payload)
		cancel()
		if err != nil && r.log != nil {
			r.log.Warn("OFCM sidecar action 失败", "mod", sidecar.ModID, "event", eventName,
				"action", action.Type, "err", err)
		}
	}
}

func (r *Runtime) scheduleTimer(sidecar Sidecar, action ofcmplugin.Action) {
	if !sidecar.HasCapability("timer.schedule") {
		return
	}
	var payload timerPayload
	if err := json.Unmarshal(action.Payload, &payload); err != nil {
		return
	}
	if payload.DelayMS < 100 || payload.DelayMS > int64(24*time.Hour/time.Millisecond) ||
		strings.TrimSpace(payload.Event) == "" {
		return
	}
	if !r.begin() {
		return
	}
	go func() {
		defer r.tasks.Done()
		timer := time.NewTimer(time.Duration(payload.DelayMS) * time.Millisecond)
		defer timer.Stop()
		select {
		case <-r.ctx.Done():
			return
		case <-timer.C:
			r.sendEvent(sidecar, ofcmplugin.Event{Name: payload.Event, Payload: payload.Payload})
		}
	}()
}

func (r *Runtime) publishEvent(sidecar Sidecar, action ofcmplugin.Action) error {
	return r.publishEventContext(r.ctx, sidecar, action)
}

func (r *Runtime) publishEventContext(ctx context.Context, sidecar Sidecar, action ofcmplugin.Action) error {
	if !sidecar.HasCapability("events.publish") {
		return fmt.Errorf("sidecar lacks events.publish capability")
	}
	var payload publishEventPayload
	if err := json.Unmarshal(action.Payload, &payload); err != nil || payload.UserID <= 0 {
		return fmt.Errorf("invalid OFCM event target or payload")
	}
	name, modID := strings.TrimSpace(payload.Event), strings.TrimSpace(sidecar.ModID)
	if name == "" || len(name) > 128 || len(modID) > 256 {
		return fmt.Errorf("invalid OFCM event identity")
	}
	if required := eventPublishCapability(name); required != "" && !sidecar.HasCapability(required) {
		return fmt.Errorf("sidecar lacks %s capability for %s", required, name)
	}
	if len(payload.Payload) == 0 {
		payload.Payload = json.RawMessage(`{}`)
	}
	if len(payload.Payload) > 64<<10 {
		return fmt.Errorf("OFCM event payload too large")
	}
	err := r.server.PublishServerEventContext(ctx, tunnel.ServerEvent{
		UserID: payload.UserID, ModID: modID, Event: name, Payload: payload.Payload,
	})
	if err == nil && r.log != nil {
		r.log.Info("OFCM sidecar publishEvent", "mod", modID, "user", payload.UserID, "event", name)
	}
	return err
}

func eventPublishCapability(eventName string) string {
	switch strings.ToLower(strings.TrimSpace(eventName)) {
	case "ofcm.map.teleport", "ofcm.interaction.prompt":
		return "content.maps"
	case "ofcm.shop.open":
		return "content.items"
	default:
		return ""
	}
}

func actionCapability(actionType string) string {
	switch strings.ToLower(strings.TrimSpace(actionType)) {
	case "grantitem":
		return "items.grant"
	case "consumeitem":
		return "items.consume"
	case "sendchat", "sendnotification":
		return "chat.send"
	case "publishevent":
		return "events.publish"
	case "setmodstate":
		return "state.write"
	case "denyrequest", "overriderequest":
		return "map.preflight"
	default:
		return ""
	}
}

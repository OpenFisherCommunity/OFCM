// Command ofcm-sidecar-example is a minimal ofcm.mod.v1 server Mod.
package main

import (
	"bufio"
	"encoding/json"
	"fmt"
	"os"
)

type request struct {
	ID     uint64          `json:"id"`
	Method string          `json:"method"`
	Params json.RawMessage `json:"params,omitempty"`
}

type response struct {
	ID     uint64          `json:"id"`
	Result json.RawMessage `json:"result,omitempty"`
	Error  string          `json:"error,omitempty"`
}

func main() {
	scanner := bufio.NewScanner(os.Stdin)
	encoder := json.NewEncoder(os.Stdout)
	for scanner.Scan() {
		var req request
		if err := json.Unmarshal(scanner.Bytes(), &req); err != nil {
			fmt.Fprintln(os.Stderr, err)
			os.Exit(2)
		}
		out := response{ID: req.ID}
		switch req.Method {
		case "handshake":
			out.Result = json.RawMessage(`{"protocol":"ofcm.mod.v1","modId":"community.example.sidecar","version":"1.0.0","capabilities":["content.items","content.maps","items.grant","items.consume","chat.send","state.write","timer.schedule","map.preflight","rpc.handle","events.publish"]}`)
		case "event":
			var event struct {
				Name    string          `json:"name"`
				Payload json.RawMessage `json:"payload"`
			}
			_ = json.Unmarshal(req.Params, &event)
			var payload struct {
				Command string `json:"command"`
				UserID  int64  `json:"userId"`
			}
			_ = json.Unmarshal(event.Payload, &payload)
			if event.Name == "rpc" {
				var rpc struct {
					ID      string          `json:"id"`
					UserID  int64           `json:"userId"`
					Method  string          `json:"method"`
					Payload json.RawMessage `json:"payload"`
				}
				_ = json.Unmarshal(event.Payload, &rpc)
				actions := []map[string]any{}
				if rpc.UserID > 0 {
					actions = append(actions, map[string]any{
						"type": "publishEvent",
						"payload": map[string]any{
							"userId": rpc.UserID,
							"event":  "ofcm.notification",
							"payload": map[string]any{
								"message":         "Server Mod handled RPC: " + rpc.Method,
								"durationSeconds": 5,
							},
						},
					})
				}
				result, _ := json.Marshal(map[string]any{
					"result":  map[string]any{"handled": true, "method": rpc.Method},
					"actions": actions,
				})
				out.Result = result
			} else if event.Name == "request" && payload.UserID > 0 {
				actions := []map[string]any{}
				if payload.Command == "1/13" || payload.Command == "1/14" {
					actions = append(actions,
						map[string]any{
							"type": "publishEvent",
							"payload": map[string]any{
								"userId": payload.UserID,
								"event":  "ofcm.notification",
								"payload": map[string]any{
									"message":         "OFCM server event channel is online",
									"durationSeconds": 6,
								},
							},
						},
						map[string]any{
							"type": "publishEvent",
							"payload": map[string]any{
								"userId": payload.UserID,
								"event":  "ofcm.shop.open",
								"payload": map[string]any{
									"shopId":      "community.example.demo_shop",
									"displayName": "OFCM Demo Shop",
									"data": map[string]any{
										"nativePanel": map[string]any{"kind": "shop", "gameObjectId": "fishing_store_01"},
										"items": []map[string]any{
											{"id": "ofcm_sample_float", "itemId": "ofcm_sample_float", "displayName": "OFCM Sample Float", "price": 12, "currency": "silver", "description": "Server-authoritative OFCM shop item."},
											{"id": "ofcm_sample_rod", "itemId": "ofcm_sample_rod", "displayName": "OFCM Sample Rod", "price": 240, "currency": "silver", "description": "Server-authoritative OFCM shop item."},
										},
									},
								},
							},
						},
						map[string]any{
							"type": "publishEvent",
							"payload": map[string]any{
								"userId": payload.UserID,
								"event":  "ofcm.interaction.prompt",
								"payload": map[string]any{
									"mapId":       "community.example.demo_map",
									"poiId":       "demo_dock",
									"kind":        "shop",
									"interaction": "community.example.demo_shop",
									"properties": map[string]any{
										"displayName": "Demo Dock Shop",
										"prompt":      "Press E to open the OFCM demo shop",
										"nativePanel": `{"kind":"shop","gameObjectId":"fishing_store_01"}`,
									},
								},
							},
						},
					)
				}
				result, _ := json.Marshal(map[string]any{"actions": actions})
				out.Result = result
			} else {
				out.Result = json.RawMessage(`{"actions":[]}`)
			}
		case "shutdown":
			out.Result = json.RawMessage(`{}`)
		default:
			out.Error = "unknown_method"
		}
		if err := encoder.Encode(out); err != nil {
			fmt.Fprintln(os.Stderr, err)
			os.Exit(2)
		}
		if req.Method == "shutdown" {
			return
		}
	}
	if err := scanner.Err(); err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(2)
	}
}

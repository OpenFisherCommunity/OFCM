package ofcmplugin

import (
	"bufio"
	"context"
	"encoding/json"
	"os"
	"testing"
	"time"
)

func TestSidecarHandshakeAndEvent(t *testing.T) {
	ctx, cancel := context.WithTimeout(context.Background(), 10*time.Second)
	defer cancel()
	host, err := Start(
		ctx,
		os.Args[0],
		[]string{"-test.run=TestOfcmHelperProcess"},
		append(os.Environ(), "RF4_OFCM_HELPER=1"),
		HandshakeRequest{Protocol: Protocol, ModID: "community.example.sidecar", Version: "1.0.0"},
		nil,
	)
	if err != nil {
		t.Fatal(err)
	}
	defer host.Close()
	result, err := host.Dispatch(ctx, Event{Name: "ping", Payload: json.RawMessage(`{"value":1}`)})
	if err != nil {
		t.Fatal(err)
	}
	if len(result.Actions) != 1 || result.Actions[0].Type != "pong" {
		t.Fatalf("result=%+v", result)
	}
}

func TestOfcmHelperProcess(t *testing.T) {
	if os.Getenv("RF4_OFCM_HELPER") != "1" {
		return
	}
	scanner := bufio.NewScanner(os.Stdin)
	encoder := json.NewEncoder(os.Stdout)
	for scanner.Scan() {
		var request rpcRequest
		if err := json.Unmarshal(scanner.Bytes(), &request); err != nil {
			os.Exit(2)
		}
		var response rpcResponse
		response.ID = request.ID
		switch request.Method {
		case "handshake":
			var handshake HandshakeRequest
			_ = json.Unmarshal(request.Params, &handshake)
			response.Result, _ = json.Marshal(HandshakeResponse{
				Protocol: Protocol, ModID: handshake.ModID, Version: handshake.Version,
				Capabilities: []string{"content.items"},
			})
		case "event":
			response.Result, _ = json.Marshal(EventResult{Actions: []Action{{
				Type: "pong", Payload: json.RawMessage(`{"ok":true}`),
			}}})
		case "shutdown":
			response.Result = json.RawMessage(`{}`)
		default:
			response.Error = "unknown_method"
		}
		_ = encoder.Encode(response)
		if request.Method == "shutdown" {
			os.Exit(0)
		}
	}
	os.Exit(0)
}

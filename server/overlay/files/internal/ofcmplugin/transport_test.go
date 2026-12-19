package ofcmplugin

import (
	"bufio"
	"context"
	"encoding/json"
	"errors"
	"os"
	"strings"
	"sync"
	"testing"
	"time"
)

// Simulate a Mod that handshakes but then stops reading stdin, or breaks
// the response stream without exiting. Neither should hold up the host.
func TestPipeSidecarProcess(t *testing.T) {
	mode := os.Getenv("OFCM_PIPE_HELPER")
	if mode == "" {
		return
	}
	in := bufio.NewScanner(os.Stdin)
	if !in.Scan() {
		os.Exit(2)
	}
	var req rpcRequest
	if json.Unmarshal(in.Bytes(), &req) != nil {
		os.Exit(3)
	}
	handshake := HandshakeResponse{Protocol: Protocol, ModID: "pipe", Version: "1"}
	if json.NewEncoder(os.Stdout).Encode(map[string]any{"id": req.ID, "result": handshake}) != nil {
		os.Exit(4)
	}
	if mode == "broken" {
		if !in.Scan() {
			os.Exit(5)
		}
		_, _ = os.Stdout.WriteString("invalid json\n")
	}
	time.Sleep(time.Minute)
	os.Exit(6)
}

func pipeSidecar(t *testing.T, mode string) *Host {
	t.Helper()
	ctx, cancel := context.WithCancel(t.Context())
	t.Cleanup(cancel)
	h, err := Start(ctx, os.Args[0], []string{"-test.run=^TestPipeSidecarProcess$"}, append(os.Environ(), "OFCM_PIPE_HELPER="+mode), HandshakeRequest{ModID: "pipe", Version: "1"}, os.Stderr)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { cancel(); _ = h.Close() })
	return h
}

func checkNoPending(t *testing.T, h *Host) {
	t.Helper()
	h.mu.Lock()
	defer h.mu.Unlock()
	if len(h.pending) != 0 {
		t.Fatalf("pending calls after return: %d", len(h.pending))
	}
}

func TestSidecarBrokenStreamReleasesCallers(t *testing.T) {
	h := pipeSidecar(t, "broken")
	ctx, cancel := context.WithTimeout(t.Context(), 3*time.Second)
	defer cancel()
	var calls sync.WaitGroup
	for range 8 {
		calls.Go(func() {
			if _, err := h.Dispatch(ctx, Event{Name: "request"}); err == nil || errors.Is(err, context.DeadlineExceeded) {
				t.Errorf("broken stream error: %v", err)
			}
		})
	}
	calls.Wait()
	if _, err := h.Dispatch(ctx, Event{Name: "late"}); err == nil {
		t.Fatal("accepted event after reader failed")
	}
	checkNoPending(t, h)
}

func TestSidecarBlockedPipeHonorsCancellationAndClose(t *testing.T) {
	h := pipeSidecar(t, "blocked")
	// A single record larger than the OS pipe buffer keeps the writer busy.
	payload := json.RawMessage(`"` + strings.Repeat("x", 2<<20) + `"`)
	send := func(event Event, timeout time.Duration) <-chan error {
		result := make(chan error, 1)
		go func() {
			ctx, cancel := context.WithTimeout(t.Context(), timeout)
			defer cancel()
			_, err := h.Dispatch(ctx, event)
			result <- err
		}()
		return result
	}
	first := send(Event{Name: "large", Payload: payload}, 500*time.Millisecond)
	select {
	case err := <-first:
		if !errors.Is(err, context.DeadlineExceeded) {
			t.Fatalf("blocked write: %v", err)
		}
	case <-time.After(3 * time.Second):
		t.Fatal("call still blocked in stdin.Write after deadline")
	}
	queued := send(Event{Name: "queued"}, 100*time.Millisecond)
	select {
	case err := <-queued:
		if !errors.Is(err, context.DeadlineExceeded) {
			t.Fatalf("queued write: %v", err)
		}
	case <-time.After(2 * time.Second):
		t.Fatal("queued call ignored deadline")
	}
	checkNoPending(t, h)
	closed := make(chan struct{})
	go func() { defer close(closed); _ = h.Close() }()
	select {
	case <-closed:
	case <-time.After(5 * time.Second):
		t.Fatal("Close waited for an unresponsive reader")
	}
	if h.cmd.ProcessState == nil {
		t.Fatal("Close did not reap child process")
	}
	if _, err := h.Dispatch(t.Context(), Event{Name: "after-close"}); err == nil {
		t.Fatal("accepted event after Close")
	}
	checkNoPending(t, h)
}

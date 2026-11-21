// Package ofcmplugin implements a versioned out-of-process protocol for
// server-side OFCM Mods. Mods never share the gameserver Go ABI.
package ofcmplugin

import (
	"bufio"
	"context"
	"encoding/json"
	"fmt"
	"io"
	"os/exec"
	"strings"
	"sync"
	"time"
)

const Protocol = "ofcm.mod.v1"

type HandshakeRequest struct {
	Protocol string `json:"protocol"`
	ModID    string `json:"modId"`
	Version  string `json:"version"`
}

type HandshakeResponse struct {
	Protocol     string   `json:"protocol"`
	ModID        string   `json:"modId"`
	Version      string   `json:"version"`
	Capabilities []string `json:"capabilities,omitempty"`
}

type Event struct {
	Name    string          `json:"name"`
	Payload json.RawMessage `json:"payload,omitempty"`
}

type Action struct {
	Type    string          `json:"type"`
	Payload json.RawMessage `json:"payload,omitempty"`
}

type EventResult struct {
	Actions []Action        `json:"actions,omitempty"`
	Result  json.RawMessage `json:"result,omitempty"`
}

type rpcRequest struct {
	ID     uint64          `json:"id"`
	Method string          `json:"method"`
	Params json.RawMessage `json:"params,omitempty"`
}

type rpcResponse struct {
	ID     uint64          `json:"id"`
	Result json.RawMessage `json:"result,omitempty"`
	Error  string          `json:"error,omitempty"`
}

type responseWaiter struct {
	result chan rpcResponse
}

type Host struct {
	cmd          *exec.Cmd
	stdin        io.WriteCloser
	stdout       io.ReadCloser
	writeMu      sync.Mutex
	mu           sync.Mutex
	nextID       uint64
	pending      map[uint64]*responseWaiter
	done         chan struct{}
	closeOnce    sync.Once
	readErr      error
	capabilities map[string]struct{}
}

// Start launches a sidecar process and completes the ofcm.mod.v1 handshake.
func Start(
	ctx context.Context,
	executable string,
	args []string,
	env []string,
	handshake HandshakeRequest,
	stderr io.Writer,
) (*Host, error) {
	if executable == "" {
		return nil, fmt.Errorf("sidecar executable is required")
	}
	if handshake.Protocol == "" {
		handshake.Protocol = Protocol
	}
	cmd := exec.CommandContext(ctx, executable, args...)
	cmd.Env = env
	if stderr != nil {
		cmd.Stderr = stderr
	}
	stdin, err := cmd.StdinPipe()
	if err != nil {
		return nil, err
	}
	stdout, err := cmd.StdoutPipe()
	if err != nil {
		_ = stdin.Close()
		return nil, err
	}
	if err := cmd.Start(); err != nil {
		_ = stdin.Close()
		_ = stdout.Close()
		return nil, err
	}
	host := &Host{
		cmd: cmd, stdin: stdin, stdout: stdout,
		pending: map[uint64]*responseWaiter{}, done: make(chan struct{}),
		capabilities: map[string]struct{}{},
	}
	go host.readLoop()
	callCtx, cancel := context.WithTimeout(ctx, 10*time.Second)
	defer cancel()
	var response HandshakeResponse
	if err := host.call(callCtx, "handshake", handshake, &response); err != nil {
		_ = host.Close()
		return nil, fmt.Errorf("sidecar handshake: %w", err)
	}
	if response.Protocol != Protocol || response.ModID != handshake.ModID || response.Version != handshake.Version {
		_ = host.Close()
		return nil, fmt.Errorf("sidecar handshake mismatch: %+v", response)
	}
	for _, capability := range response.Capabilities {
		capability = strings.ToLower(strings.TrimSpace(capability))
		if capability != "" {
			host.capabilities[capability] = struct{}{}
		}
	}
	return host, nil
}

// HasCapability reports whether the sidecar advertised the capability during
// the handshake. The OFCM host must additionally intersect this with the
// capabilities approved in mod.json.
func (h *Host) HasCapability(capability string) bool {
	if h == nil {
		return false
	}
	_, ok := h.capabilities[strings.ToLower(strings.TrimSpace(capability))]
	return ok
}

// Dispatch sends one event and returns actions proposed by the sidecar.
func (h *Host) Dispatch(ctx context.Context, event Event) (EventResult, error) {
	var result EventResult
	if err := h.call(ctx, "event", event, &result); err != nil {
		return EventResult{}, err
	}
	return result, nil
}

func (h *Host) call(ctx context.Context, method string, params any, result any) error {
	raw, err := json.Marshal(params)
	if err != nil {
		return err
	}
	h.mu.Lock()
	h.nextID++
	id := h.nextID
	waiter := &responseWaiter{result: make(chan rpcResponse, 1)}
	h.pending[id] = waiter
	h.mu.Unlock()

	request, err := json.Marshal(rpcRequest{ID: id, Method: method, Params: raw})
	if err != nil {
		return err
	}
	h.writeMu.Lock()
	_, err = h.stdin.Write(append(request, '\n'))
	h.writeMu.Unlock()
	if err != nil {
		h.removePending(id)
		return err
	}
	select {
	case response := <-waiter.result:
		if response.Error != "" {
			return fmt.Errorf("%s", response.Error)
		}
		if result == nil || len(response.Result) == 0 {
			return nil
		}
		return json.Unmarshal(response.Result, result)
	case <-h.done:
		return fmt.Errorf("sidecar exited: %w", h.readErr)
	case <-ctx.Done():
		h.removePending(id)
		return ctx.Err()
	}
}

func (h *Host) readLoop() {
	defer close(h.done)
	scanner := bufio.NewScanner(h.stdout)
	scanner.Buffer(make([]byte, 4096), 1024*1024)
	for scanner.Scan() {
		var response rpcResponse
		if err := json.Unmarshal(scanner.Bytes(), &response); err != nil {
			h.readErr = err
			return
		}
		h.mu.Lock()
		waiter := h.pending[response.ID]
		delete(h.pending, response.ID)
		h.mu.Unlock()
		if waiter != nil {
			waiter.result <- response
		}
	}
	h.readErr = scanner.Err()
}

func (h *Host) removePending(id uint64) {
	h.mu.Lock()
	delete(h.pending, id)
	h.mu.Unlock()
}

// Close asks the sidecar to stop and then reaps the process.
func (h *Host) Close() error {
	var closeErr error
	h.closeOnce.Do(func() {
		ctx, cancel := context.WithTimeout(context.Background(), 2*time.Second)
		defer cancel()
		_ = h.call(ctx, "shutdown", struct{}{}, nil)
		_ = h.stdin.Close()
		if h.cmd.Process != nil {
			_ = h.cmd.Process.Kill()
		}
		closeErr = h.cmd.Wait()
	})
	return closeErr
}

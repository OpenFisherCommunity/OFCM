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

type pendingWrite struct {
	ctx  context.Context
	line []byte
}

type Host struct {
	cmd          *exec.Cmd
	stdin        io.WriteCloser
	stdout       io.ReadCloser
	writes       chan pendingWrite
	workers      sync.WaitGroup
	mu           sync.Mutex
	nextID       uint64
	pending      map[uint64]chan rpcResponse
	done         chan struct{}
	closeOnce    sync.Once
	stopOnce     sync.Once
	transportErr error // published by closing done
	closing      bool  // guarded by mu
	closeErr     error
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
		cmd: cmd, stdin: stdin, stdout: stdout, writes: make(chan pendingWrite),
		pending: map[uint64]chan rpcResponse{}, done: make(chan struct{}),
		capabilities: map[string]struct{}{},
	}
	host.workers.Go(host.readLoop)
	host.workers.Go(host.writeLoop)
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
	if err := ctx.Err(); err != nil {
		return err
	}
	raw, err := json.Marshal(params)
	if err != nil {
		return err
	}
	h.mu.Lock()
	if h.closing && method != "shutdown" {
		h.mu.Unlock()
		return io.ErrClosedPipe
	}
	select {
	case <-h.done:
		h.mu.Unlock()
		return h.transportErr
	default:
	}
	h.nextID++
	id := h.nextID
	reply := make(chan rpcResponse, 1)
	h.pending[id] = reply
	h.mu.Unlock()
	defer h.removePending(id)

	request, err := json.Marshal(rpcRequest{ID: id, Method: method, Params: raw})
	if err != nil {
		return err
	}
	select {
	case h.writes <- pendingWrite{ctx: ctx, line: append(request, '\n')}:
	case <-h.done:
		return h.transportErr
	case <-ctx.Done():
		return ctx.Err()
	}
	select {
	case response := <-reply:
		if response.Error != "" {
			return fmt.Errorf("%s", response.Error)
		}
		if result == nil || len(response.Result) == 0 {
			return nil
		}
		return json.Unmarshal(response.Result, result)
	case <-h.done:
		return h.transportErr
	case <-ctx.Done():
		return ctx.Err()
	}
}

// One writer per sidecar preserves line boundaries. A stuck OS write can
// occupy only this worker. Callers waiting to submit or receive can cancel.
func (h *Host) writeLoop() {
	for {
		select {
		case <-h.done:
			return
		case write := <-h.writes:
			if write.ctx.Err() != nil {
				continue
			}
			if _, err := h.stdin.Write(write.line); err != nil {
				h.stop(err)
				return
			}
		}
	}
}

func (h *Host) stop(err error) {
	h.stopOnce.Do(func() {
		h.transportErr = fmt.Errorf("sidecar transport: %w", err)
		close(h.done)
	})
}

func (h *Host) readLoop() {
	scanner := bufio.NewScanner(h.stdout)
	scanner.Buffer(make([]byte, 4096), 1024*1024)
	for scanner.Scan() {
		var response rpcResponse
		if err := json.Unmarshal(scanner.Bytes(), &response); err != nil {
			h.stop(err)
			return
		}
		h.mu.Lock()
		reply := h.pending[response.ID]
		delete(h.pending, response.ID)
		h.mu.Unlock()
		if reply != nil {
			reply <- response
		}
	}
	if err := scanner.Err(); err != nil {
		h.stop(err)
	} else {
		h.stop(io.EOF)
	}
}

func (h *Host) removePending(id uint64) {
	h.mu.Lock()
	delete(h.pending, id)
	h.mu.Unlock()
}

// Close asks the sidecar to stop and then reaps the process.
func (h *Host) Close() error {
	h.closeOnce.Do(func() {
		h.mu.Lock()
		h.closing = true
		h.mu.Unlock()
		ctx, cancel := context.WithTimeout(context.Background(), 2*time.Second)
		defer cancel()
		_ = h.call(ctx, "shutdown", struct{}{}, nil)
		h.stop(io.ErrClosedPipe)
		// Kill before closing the pipes. On Windows a synchronous stdin
		// write can otherwise keep Close waiting for a non-reading child.
		_ = h.cmd.Process.Kill()
		h.closeErr = h.cmd.Wait()
		h.workers.Wait()
	})
	return h.closeErr
}

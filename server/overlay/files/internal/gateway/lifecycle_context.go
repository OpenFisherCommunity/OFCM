package gateway

import "context"

// withRealtimeLifecycle returns a context canceled when the realtime server
// begins shutdown. Overlay admission and handshake work must use this context
// instead of context.Background, otherwise a grace-period wait can keep a
// closing gateway alive.
func withRealtimeLifecycle(stop <-chan struct{}) (context.Context, context.CancelFunc) {
	ctx, cancel := context.WithCancel(context.Background())
	go func() {
		select {
		case <-stop:
			cancel()
		case <-ctx.Done():
		}
	}()
	return ctx, cancel
}

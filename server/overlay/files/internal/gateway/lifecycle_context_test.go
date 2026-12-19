package gateway

import (
	"context"
	"testing"
	"time"
)

func TestWithRealtimeLifecycleCancelsWaitingWork(t *testing.T) {
	stop := make(chan struct{})
	ctx, cancel := withRealtimeLifecycle(stop)
	defer cancel()
	close(stop)
	select {
	case <-ctx.Done():
	case <-time.After(time.Second):
		t.Fatal("lifecycle context was not canceled")
	}
	if ctx.Err() != context.Canceled {
		t.Fatalf("context error = %v, want context.Canceled", ctx.Err())
	}
}

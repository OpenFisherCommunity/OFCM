package gameserver

import (
	"encoding/json"
	"net"
	"testing"
	"time"

	"rf4server/internal/config"
	"rf4server/internal/logging"
	"rf4server/internal/tunnel"
)

func TestPublishOfcmEventWritesServerEventRecord(t *testing.T) {
	gatewayConn, serverConn := ofcmTunnelPair(t)
	t.Cleanup(func() { _ = gatewayConn.Close() })
	t.Cleanup(func() { _ = serverConn.Close() })

	srv := NewServer(config.Game{}, logging.Discard(), nil)
	sess := newSession(srv, 42, "token", 1000001, serverConn)
	sess.admitted.Store(true)
	srv.mu.Lock()
	srv.sessions[sess.ID] = sess
	srv.mu.Unlock()

	if err := srv.PublishOfcmEvent(
		1000001,
		"community.example",
		"ofcm.notification",
		json.RawMessage(`{"message":"hello"}`),
	); err != nil {
		t.Fatal(err)
	}

	recordType, sessionID, payload, err := gatewayConn.ReadRecord()
	if err != nil {
		t.Fatal(err)
	}
	if recordType != tunnel.TypeServerEvent || sessionID != sess.ID {
		t.Fatalf("record type=%v sid=%d", recordType, sessionID)
	}
	var event tunnel.ServerEvent
	if err := json.Unmarshal(payload, &event); err != nil {
		t.Fatal(err)
	}
	if event.UserID != 1000001 || event.ModID != "community.example" ||
		event.Event != "ofcm.notification" || string(event.Payload) != `{"message":"hello"}` {
		t.Fatalf("event=%+v", event)
	}
}

func TestPublishOfcmEventRequiresOnlineTarget(t *testing.T) {
	srv := NewServer(config.Game{}, logging.Discard(), nil)
	if err := srv.PublishOfcmEvent(1000001, "community.example", "ofcm.notification", nil); err == nil {
		t.Fatal("offline target should fail")
	}
}

func ofcmTunnelPair(t *testing.T) (*tunnel.Conn, *tunnel.Conn) {
	t.Helper()
	listener, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = listener.Close() })

	type result struct {
		conn *tunnel.Conn
		err  error
	}
	serverCh := make(chan result, 1)
	go func() {
		conn, err := listener.Accept()
		if err != nil {
			serverCh <- result{err: err}
			return
		}
		serverConn, err := tunnel.HandshakeServer(conn, "ofcm-test")
		serverCh <- result{conn: serverConn, err: err}
	}()

	conn, err := net.DialTimeout("tcp", listener.Addr().String(), time.Second)
	if err != nil {
		t.Fatal(err)
	}
	gatewayConn, err := tunnel.HandshakeClient(conn, "ofcm-test")
	if err != nil {
		t.Fatal(err)
	}
	serverResult := <-serverCh
	if serverResult.err != nil {
		t.Fatal(serverResult.err)
	}
	return gatewayConn, serverResult.conn
}

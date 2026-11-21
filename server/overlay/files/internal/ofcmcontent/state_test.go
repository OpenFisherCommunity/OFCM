package ofcmcontent

import (
	"encoding/json"
	"strings"
	"testing"
)

func TestNormalizeModStateRequiresBoundedObject(t *testing.T) {
	normalized, err := NormalizeModState("community.example", json.RawMessage(`{"enabled":true}`))
	if err != nil || string(normalized) != `{"enabled":true}` {
		t.Fatalf("normalized=%s err=%v", normalized, err)
	}
	if _, err := NormalizeModState("community.example", json.RawMessage(`[]`)); err == nil {
		t.Fatal("expected array rejection")
	}
	oversized := json.RawMessage(`{"value":"` + strings.Repeat("x", MaxModStateBytes) + `"}`)
	if _, err := NormalizeModState("community.example", oversized); err == nil {
		t.Fatal("expected size rejection")
	}
}

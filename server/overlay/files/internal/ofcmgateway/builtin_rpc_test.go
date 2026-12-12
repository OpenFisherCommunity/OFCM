package ofcmgateway

import "testing"

func TestBuiltinForwardedRPCsDoNotRequireSidecarCapability(t *testing.T) {
	for _, method := range []string{"ofcm.shop.buy", "ofcm.items.grant", "ofcm.map.teleport", "ofcm.fishing.snapshot"} {
		if !isBuiltinForwardedRPC(method) {
			t.Fatalf("expected %s to be built-in", method)
		}
	}
	if isBuiltinForwardedRPC("community.example.unknown") {
		t.Fatal("unknown Mod RPC must still require rpc.handle")
	}
}

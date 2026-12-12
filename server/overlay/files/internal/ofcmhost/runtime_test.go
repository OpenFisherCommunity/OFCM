package ofcmhost

import (
	"testing"
	"time"

	"rf4server/internal/store"
)

func TestActionCapabilityMapping(t *testing.T) {
	cases := map[string]string{
		"grantItem": "items.grant", "consumeItem": "items.consume",
		"sendChat": "chat.send", "sendNotification": "chat.send",
		"setModState": "state.write", "publishEvent": "events.publish", "unknown": "",
	}
	for action, want := range cases {
		if got := actionCapability(action); got != want {
			t.Fatalf("action %s capability=%q want %q", action, got, want)
		}
	}
}

func TestEventPublishCapabilityMapping(t *testing.T) {
	cases := map[string]string{
		"ofcm.map.teleport": "content.maps", "ofcm.shop.open": "content.items",
		"ofcm.interaction.prompt": "content.maps", "ofcm.notification": "",
	}
	for event, want := range cases {
		if got := eventPublishCapability(event); got != want {
			t.Fatalf("event %s capability=%q want %q", event, got, want)
		}
	}
}

func TestBuildFishingSnapshotProjectsPendingFish(t *testing.T) {
	snapshot := buildFishingSnapshot([]*store.FishingState{
		{
			GearGUID: "gear-1", CastActive: true, Hooked: true,
			DepthCM: 245,
			Pending: &store.FishingFish{
				FishGUID: "fish-1", Species: "pike", Grade: 3,
				WeightG: 4200, LengthM: 0.81,
			},
		},
	}, time.Unix(123, 0))
	if snapshot.At != 123 || len(snapshot.Rods) != 1 {
		t.Fatalf("snapshot=%+v", snapshot)
	}
	rod := snapshot.Rods[0]
	if rod.State != "fighting" || rod.FishGUID != "fish-1" || rod.WeightG != 4200 || rod.Stamina != -1 {
		t.Fatalf("rod=%+v", rod)
	}
}

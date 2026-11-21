package ofcmhost

import "testing"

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

package gameserver

import (
	"encoding/json"
	"fmt"
	"strings"
	"testing"
	"time"
)

func TestVisitWeatherScope(t *testing.T) {
	cycle := func(row string, n int) string {
		return fmt.Sprintf(`{"version":1,"hours":[%s]}`, strings.TrimSuffix(strings.Repeat(row+",", n), ","))
	}
	clear := "[18,0,0,0,9,1,0,2]"
	wet := "[9,1,0.8,0,18,2,0.15,1]"
	for _, bad := range []string{cycle(clear, 23), cycle(wet, 745), cycle("[1,2]", 24), cycle("[null,1,0,0,9,0,0,1]", 24), cycle("[1,1,0,0,-1,1,0,1]", 24)} {
		if json.Unmarshal([]byte(bad), new(waterClimate)) == nil {
			t.Fatal("accepted invalid schedule")
		}
	}
	makeVisit := func(id, row string) ofcmVisit {
		climate := new(waterClimate)
		if err := json.Unmarshal([]byte(cycle(row, 24)), climate); err != nil {
			t.Fatal(err)
		}
		return ofcmVisit{ID: id, Key: id, Host: "home", Water: &islandWater{Climate: climate}}
	}
	a, b := makeVisit("a", clear), makeVisit("b", wet)
	s := new(Session)
	for _, h := range []int64{0, 23, 24, 10001} {
		now := time.Unix(worldDayEpochUnix+h*realSecPerGameHour+75, 0)
		s.SetState(visitSlot, a)
		if v := s.weatherAt("a", now); !v.known || v.airTemp != 18 || v.wind != 2.5 || v.kind != fishingWeatherClear {
			t.Fatal(v)
		}
		s.SetState(visitSlot, b)
		if s.weatherAt("a", now).known || s.weatherAt("home", now).known {
			t.Fatal("leaked forecast")
		}
		if v := s.weatherAt("b", now); !v.known || v.airTemp != 9 || v.wind != 5 || v.kind != fishingWeatherHeavyRain {
			t.Fatal(v)
		}
		s.SetState(visitSlot, ofcmVisit{})
		if s.weatherAt("b", now).known {
			t.Fatal("retained forecast")
		}
	}
}

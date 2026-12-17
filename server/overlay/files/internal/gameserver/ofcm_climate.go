package gameserver

import (
	"bytes"
	"encoding/json"
	"errors"
	"math"
)

// Climate belongs to the active visit only. It never mutates the stock
// weather cache, which is indexed by level and shared by other operations.
type waterClimate struct {
	hours      []fishingWeatherHour
	directions []int
}

func (c *waterClimate) UnmarshalJSON(data []byte) error {
	var schedule struct {
		Version int
		Hours   []json.RawMessage
	}
	invalid := errors.New("invalid_water_climate")
	if json.Unmarshal(data, &schedule) != nil || schedule.Version != 1 ||
		len(schedule.Hours) == 0 || len(schedule.Hours) > 31*24 || len(schedule.Hours)%24 != 0 {
		return invalid
	}
	for _, raw := range schedule.Hours {
		var v []float32
		if bytes.Contains(raw, []byte("null")) || json.Unmarshal(raw, &v) != nil || len(v) != 8 ||
			v[0] < -60 || v[0] > 60 || v[1] < 0 || v[1] > 1 || v[2] < 0 || v[2] > 1 ||
			v[3] < 0 || v[3] > 1 || v[4] < 0 || v[4] > 180 || v[5] < 0 || v[5] > 8 ||
			v[5] != float32(int(v[5])) || v[6] < 0 || v[6] > 1 || v[7] < 0 || v[7] > 3 || v[7] != float32(int(v[7])) {
			return invalid
		}
		c.directions = append(c.directions, int(v[5]))
		c.hours = append(c.hours, fishingWeatherHour{airTemp: float64(v[0]), cloud: float64(v[1]),
			rain: float64(v[2]), thunder: float64(v[3]), wind: float64(v[4]) / 3.6, fog: float64(v[6]), waterCategory: int(v[7])})
	}
	return nil
}

// Reuse the simulator's interpolation and two-hour trend even across the
// cycle boundary. Do not cache a finite plan that expires during long trips.
func (c *waterClimate) around(at float64) fishingWeatherPlan {
	first := int64(math.Floor(at)) - 2
	n := int64(len(c.hours))
	hours := make([]fishingWeatherHour, 4)
	for i := range hours {
		t := first + int64(i)
		hours[i] = c.hours[(t%n+n)%n]
		hours[i].at = t
	}
	return fishingWeatherPlan{hours: hours}
}

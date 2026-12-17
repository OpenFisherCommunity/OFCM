package ofcmgateway

import (
	"bytes"
	"context"
	"database/sql"
	"encoding/json"
	"errors"
)

// Both views use the same definition of a retained catch.
const keptCatch = "uid=? AND source='keep' AND weight_g>0 AND fish_key<>''"

func (s *RPCService) catchSummary(ctx context.Context, uid int64, _ string, req objectAction) (json.RawMessage, error) {
	if req.Action != "inspect" {
		return nil, errors.New("unsupported_object_action")
	}
	var out struct {
		ObjectID string `json:"objectId"`
		Action   string `json:"action"`
		Count    int64  `json:"count"`
		Species  int64  `json:"speciesCount"`
		Weight   int64  `json:"weightG"`
	}
	out.ObjectID, out.Action = req.ObjectID, req.Action
	err := s.db.db.SQL.QueryRowContext(ctx, "SELECT COUNT(*), COUNT(DISTINCT fish_key), COALESCE(SUM(weight_g),0) FROM catch_log WHERE "+keptCatch, uid).Scan(&out.Count, &out.Species, &out.Weight)
	if err != nil {
		return nil, err
	}
	return json.Marshal(out)
}

type journalEntry struct {
	Species  string `json:"species"`
	WeightG  int64  `json:"weightG"`
	LengthCM int64  `json:"lengthCm"`
}

func (s *RPCService) catchJournal(ctx context.Context, uid int64, key string, req objectAction) (json.RawMessage, error) {
	var entry *journalEntry
	switch req.Action {
	case "inspect":
		snap, found, err := s.db.GetPlayerModState(ctx, uid, key)
		if err != nil {
			return nil, err
		}
		if found && json.Unmarshal(snap.State, &entry) != nil {
			return nil, errors.New("invalid_object_state")
		}
	case "last", "best", "mark":
		order := "ts DESC, id DESC"
		if req.Action == "best" {
			order = "weight_g DESC, " + order
		}
		var row journalEntry
		err := s.db.db.SQL.QueryRowContext(ctx, `
          SELECT COALESCE(NULLIF(c.name_zh,''),(SELECT MAX(NULLIF(f.name_zh,'')) FROM loc_fish f
            WHERE f.fish_key=c.fish_key),c.fish_key), c.weight_g,CAST(ROUND(COALESCE(c.length_m,0)*100) AS INTEGER)
          FROM catch_log c WHERE `+keptCatch+`
          ORDER BY `+order+` LIMIT 1`, uid).Scan(&row.Species, &row.WeightG, &row.LengthCM)
		if err != nil && !errors.Is(err, sql.ErrNoRows) {
			return nil, err
		}
		if err == nil {
			entry = &row
		}
		if req.Action == "mark" && entry != nil {
			snap, _, err := s.db.GetPlayerModState(ctx, uid, key)
			if err != nil {
				return nil, err
			}
			body, err := json.Marshal(entry)
			if err != nil {
				return nil, err
			}
			if !bytes.Equal(body, snap.State) {
				if _, err = s.db.SetPlayerModState(ctx, uid, key, snap.Revision, body); err != nil {
					return nil, err
				}
			}
		}
	default:
		return nil, errors.New("unsupported_object_action")
	}
	return json.Marshal(struct {
		ObjectID string        `json:"objectId"`
		Action   string        `json:"action"`
		Entry    *journalEntry `json:"entry"`
	}{req.ObjectID, req.Action, entry})
}

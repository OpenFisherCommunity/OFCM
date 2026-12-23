package ofcmmod

import (
	"encoding/json"
	"fmt"
	"regexp"
	"strings"
)

var contentIDPart = regexp.MustCompile("^[A-Za-z0-9_-]+$")

// Expand only declarations that opt in by omitting id. Keep the original JSON
// for existing packs and preserve integer precision in serverAttributes.
func expandContentIDs(owner string, entries []json.RawMessage) ([]json.RawMessage, error) {
	var out []json.RawMessage
	for _, raw := range entries {
		var fields map[string]json.RawMessage
		if err := json.Unmarshal(raw, &fields); err != nil || fields == nil {
			return nil, fmt.Errorf("expected a content object")
		}
		var kind string
		if err := json.Unmarshal(fields["kind"], &kind); err != nil {
			return nil, fmt.Errorf("missing or invalid content kind")
		}
		kind = strings.ToLower(strings.TrimSpace(kind))
		_, explicit := fields["id"]
		var item map[string]json.RawMessage
		if kind == "gear" {
			if err := json.Unmarshal(fields["item"], &item); err != nil && !explicit {
				return nil, fmt.Errorf("gear requires an item object: %w", err)
			}
			if _, hasID := item["id"]; !explicit || item != nil && !hasID {
				if item == nil {
					return nil, fmt.Errorf("gear requires an item object")
				}
				item["kind"] = json.RawMessage(`"item"`)
				if !hasID {
					if err := assignContentID(owner, "item", item, nil); err != nil {
						return nil, err
					}
				}
				if _, ok := item["displayName"]; !ok && fields["displayName"] != nil {
					item["displayName"] = fields["displayName"]
				}
				nested, err := json.Marshal(item)
				if err != nil {
					return nil, err
				}
				out = append(out, nested)
			}
		}
		if !explicit {
			if err := assignContentID(owner, kind, fields, item); err != nil {
				return nil, err
			}
			var err error
			raw, err = json.Marshal(fields)
			if err != nil {
				return nil, err
			}
		}
		out = append(out, raw)
	}
	return out, nil
}

// Match ContentFileLoader.ContentId. Never use file order or display names.
func assignContentID(owner, kind string, fields, item map[string]json.RawMessage) error {
	key := map[string]string{"item": "systemId", "fish": "fishKey", "map": "mapKey"}[kind]
	source := fields["localId"]
	if source == nil {
		if kind == "gear" {
			source = item["localId"]
			if source == nil {
				source = item["systemId"]
			}
		} else if key != "" {
			source = fields[key]
		}
	}
	var name string
	if err := json.Unmarshal(source, &name); err != nil {
		return fmt.Errorf("cannot derive %s id: supply localId or an explicit id", kind)
	}
	name = strings.TrimSpace(name)
	part := strings.TrimPrefix(name, "@")
	id := owner + ".auto." + kind + "." + part
	if !contentIDPart.MatchString(kind) || !contentIDPart.MatchString(part) || len(id) > 256 {
		return fmt.Errorf("invalid generated content id %q", id)
	}
	fields["id"], _ = json.Marshal(id)
	if key != "" {
		if fields[key] == nil {
			fields[key], _ = json.Marshal("@" + part)
		} else {
			var value string
			if json.Unmarshal(fields[key], &value) != nil || strings.TrimSpace(value) == "" {
				return fmt.Errorf("content %s requires a non-empty %s", id, key)
			}
		}
	}
	return nil
}

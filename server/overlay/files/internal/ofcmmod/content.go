package ofcmmod

import (
	"bytes"
	"encoding/json"
	"fmt"
	"os"
	"sort"
	"strconv"
	"strings"

	"rf4server/internal/ofcmcontent"
)

type PackageContent struct {
	RequiresRuntime *ofcmcontent.RuntimeRequirements
	Definitions     []ofcmcontent.ContentDefinition
	Items           []ofcmcontent.ItemDefinition
}

type contentFile struct {
	Content []json.RawMessage `json:"content"`
}

type contentHeader struct {
	ID          string `json:"id"`
	Kind        string `json:"kind"`
	DisplayName string `json:"displayName"`
}

type rawContentEntry struct {
	ID               string            `json:"id"`
	OwnerModID       string            `json:"ownerModId"`
	Kind             string            `json:"kind"`
	DisplayName      string            `json:"displayName"`
	Properties       map[string]string `json:"properties"`
	Data             json.RawMessage   `json:"data"`
	SystemID         string            `json:"systemId"`
	CategoryID       int64             `json:"categoryId"`
	NumericID        int64             `json:"numericId"`
	ConfigType       string            `json:"configType"`
	ConfigFields     map[string]string `json:"configFields"`
	ServerAttributes json.RawMessage   `json:"serverAttributes"`
	AssetIDs         []string          `json:"assetIds"`
	TemplateSystemID string            `json:"templateSystemId"`
}

// LoadContent parses the server-side content files of a dual-sided Mod.
func LoadContent(manifest *Manifest) (PackageContent, error) {
	if manifest == nil || manifest.Server == nil || !manifest.Server.Enabled {
		return PackageContent{}, nil
	}
	var definitions []ofcmcontent.ContentDefinition
	var items []ofcmcontent.ItemDefinition
	localItems := make(map[string]string)
	seen := make(map[string]struct{})
	for _, relative := range manifest.Server.ContentFiles {
		full, err := packageFile(manifest.Directory, relative)
		if err != nil {
			return PackageContent{}, err
		}
		data, err := os.ReadFile(full)
		if err != nil {
			return PackageContent{}, fmt.Errorf("read content file %s: %w", relative, err)
		}
		var file contentFile
		if err := json.Unmarshal(data, &file); err != nil {
			return PackageContent{}, fmt.Errorf("parse content file %s: %w", relative, err)
		}
		entries, err := expandContentIDs(manifest.ID, file.Content)
		if err != nil {
			return PackageContent{}, fmt.Errorf("content file %s: %w", relative, err)
		}
		for _, raw := range entries {
			var header contentHeader
			if err := json.Unmarshal(raw, &header); err != nil {
				return PackageContent{}, fmt.Errorf("parse content header in %s: %w", relative, err)
			}
			header.ID = strings.TrimSpace(header.ID)
			header.Kind = strings.TrimSpace(header.Kind)
			if header.ID == "" || header.Kind == "" {
				return PackageContent{}, fmt.Errorf("content in %s requires id and kind", relative)
			}
			if !strings.HasPrefix(header.ID, manifest.ID+".") {
				return PackageContent{}, fmt.Errorf("content id %s is outside mod %s", header.ID, manifest.ID)
			}
			if _, exists := seen[header.ID]; exists {
				return PackageContent{}, fmt.Errorf("duplicate content id %s", header.ID)
			}
			seen[header.ID] = struct{}{}

			var entry rawContentEntry
			if err := json.Unmarshal(raw, &entry); err != nil {
				return PackageContent{}, fmt.Errorf("parse content %s: %w", header.ID, err)
			}
			entry.Properties = normalizedStringMap(entry.Properties)
			entry.Data, err = normalizeObject(entry.Data)
			if err != nil {
				return PackageContent{}, fmt.Errorf("content %s data: %w", header.ID, err)
			}

			if strings.EqualFold(header.Kind, "fish") || strings.EqualFold(header.Kind, "map") {
				if err := normalizeFishAndMapFields(manifest, header.Kind, raw, &entry); err != nil {
					return PackageContent{}, fmt.Errorf("content %s: %w", header.ID, err)
				}
			}

			if strings.EqualFold(header.Kind, "item") && entry.SystemID != "" {
				item, err := parseItem(manifest.ID, entry)
				if err != nil {
					return PackageContent{}, err
				}
				items = append(items, item)
				if key := strings.TrimSpace(entry.SystemID); strings.HasPrefix(key, "@") {
					localItems[key] = item.SystemID
				}
				declared := entry.Properties
				entry.Properties = itemProperties(item)
				for _, key := range []string{"exportItem", "placementTags"} {
					if value := declared[key]; value != "" {
						entry.Properties[key] = value
					}
				}
			} else if strings.EqualFold(header.Kind, "item") {
				return PackageContent{}, fmt.Errorf("item content %s requires systemId", header.ID)
			}

			definitions = append(definitions, ofcmcontent.ContentDefinition{
				ID: header.ID, OwnerModID: manifest.ID, Kind: header.Kind,
				DisplayName: header.DisplayName, Properties: entry.Properties, Data: entry.Data,
			})
		}
	}
	// Shops can precede their items, including in a different content file.
	for i := range definitions {
		d := &definitions[i]
		if len(localItems) != 0 && strings.EqualFold(d.Kind, "shop") && bytes.Contains(d.Data, []byte("@")) {
			data, err := resolveShopItems(d.Data, localItems)
			if err != nil {
				return PackageContent{}, fmt.Errorf("shop %s: %w", d.ID, err)
			}
			d.Data = data
		}
	}
	normalizedDefinitions, err := ofcmcontent.NormalizeContent(definitions)
	if err != nil {
		return PackageContent{}, err
	}
	normalizedItems, err := ofcmcontent.NormalizeItems(items)
	if err != nil {
		return PackageContent{}, err
	}
	sort.Slice(normalizedDefinitions, func(i, j int) bool { return normalizedDefinitions[i].ID < normalizedDefinitions[j].ID })
	features, err := packageRuntime(manifest, normalizedDefinitions)
	if err != nil {
		return PackageContent{}, err
	}
	return PackageContent{Definitions: normalizedDefinitions, Items: normalizedItems, RequiresRuntime: features}, nil
}

// The typed client format puts map and fish fields at the top level. Preserve the
// existing data object used by the store and fill in missing typed fields.
func normalizeFishAndMapFields(manifest *Manifest, kind string, raw json.RawMessage, entry *rawContentEntry) error {
	owner := manifest.ID
	var data, fields map[string]any
	if err := json.Unmarshal(entry.Data, &data); err != nil {
		return err
	}
	if err := json.Unmarshal(raw, &fields); err != nil {
		return err
	}
	if strings.EqualFold(kind, "map") {
		// A shared client/server declaration can put these fields at the top level.
		for _, key := range []string{"mapKey", "sceneName", "sceneAssetPath", "serverLocationKey"} {
			value, ok := fields[key]
			if !ok || value == nil {
				continue
			}
			text, ok := value.(string)
			if !ok {
				return fmt.Errorf("invalid map field %s", key)
			}
			text = strings.TrimSpace(text)
			if text == "" {
				continue
			}
			if existing := entry.Properties[key]; existing != "" && existing != text {
				return fmt.Errorf("conflicting map field %s", key)
			}
			entry.Properties[key] = text
		}
		if key := entry.Properties["mapKey"]; strings.HasPrefix(key, "@") {
			resolved, err := resolveSystemID(owner, key)
			if err != nil {
				return err
			}
			entry.Properties["mapKey"] = resolved
			for _, alias := range []string{"mapKey", "map_key"} {
				if entry.Properties[alias] == key {
					entry.Properties[alias] = resolved
				}
				if text, ok := data[alias].(string); ok && strings.TrimSpace(text) == key {
					data[alias] = resolved
				}
			}
		}
	}
	if strings.EqualFold(kind, "fish") {
		for _, key := range []string{"fishKey", "scientificName", "mapKeys", "weight", "minWeightG", "maxWeightG",
			"trophyWeightG", "trophyLineG", "superTrophyLineG", "rarity", "lengthK", "lengthP", "modelAssetIds", "baits"} {
			value, ok := fields[key]
			if _, nested := data[key]; ok && !nested {
				data[key] = value
			}
		}
		if maps, ok := data["mapKeys"].([]any); ok {
			for i, value := range maps {
				if key, ok := value.(string); ok && strings.HasPrefix(strings.TrimSpace(key), "@") {
					resolved, err := resolveSystemID(owner, key)
					if err != nil {
						return err
					}
					maps[i] = resolved
				}
			}
		}
		var canonical string
		for _, name := range []string{"fishKey", "fish_key"} {
			for _, value := range []any{fields[name], data[name], entry.Properties[name]} {
				if value == nil || value == "" {
					continue
				}
				key, ok := value.(string)
				if !ok {
					return fmt.Errorf("invalid %s", name)
				}
				resolved, err := resolveSystemID(owner, key)
				if err != nil {
					return err
				}
				if canonical != "" && canonical != resolved {
					return fmt.Errorf("conflicting fish keys")
				}
				canonical = resolved
			}
			if _, ok := entry.Properties[name]; ok {
				entry.Properties[name] = canonical
			}
			if _, ok := data[name]; ok {
				data[name] = canonical
			}
		}
		if canonical != "" {
			data["fishKey"] = canonical
		}
	} else if roster, ok := data["fishRoster"].([]any); ok {
		aliases := map[string]string{}
		seen := map[string]bool{}
		for i, value := range roster {
			source, imported := owner, false
			var key string
			var err error
			switch row := value.(type) {
			case string:
				key, err = resolveSystemID(owner, row)
				roster[i] = key
			case map[string]any:
				rawID, valid := row["fishKey"].(string)
				if !valid && row["fishKey"] != nil {
					return fmt.Errorf("fishRoster[%d]: fishKey must be a string", i)
				}
				if rawSource, exists := row["providerModId"]; exists {
					imported = true
					source, _ = rawSource.(string)
					source = strings.TrimSpace(source)
					if source == "" || source == owner || !contains(manifest.Dependencies, source) {
						return fmt.Errorf("fishRoster[%d] requires a direct dependency on %q", i, source)
					}
					if strings.TrimSpace(rawID) == "" {
						return fmt.Errorf("fishRoster[%d] %s requires fishKey", i, source)
					}
					if rawWeight, ok := row["weight"]; ok {
						if w, ok := rawWeight.(float64); !ok || w <= 0 {
							return fmt.Errorf("fishRoster[%d] %s requires a positive weight", i, source)
						}
					}
					row["providerModId"] = source
				}
				// Local rosters also accept the legacy fields used by the store.
				// Imports above still require an explicit fishKey.
				if !imported && strings.TrimSpace(rawID) == "" {
					for _, field := range []string{"fish_key", "systemId", "id"} {
						if alias, ok := row[field].(string); ok && strings.TrimSpace(alias) != "" {
							rawID = alias
							break
						}
					}
				}
				key, err = resolveSystemID(source, rawID)
				if strings.HasPrefix(rawID, "@") {
					if prior, ok := aliases[rawID]; ok && prior != key {
						aliases[rawID] = ""
					} else {
						aliases[rawID] = key
					}
				}
				row["fishKey"] = key
			default:
				return fmt.Errorf("fishRoster[%d]: expected a fish key or object", i)
			}
			if err != nil {
				return fmt.Errorf("fishRoster[%d]: %w", i, err)
			}
			if key == "" {
				return fmt.Errorf("fishRoster[%d]: expected a non-empty fishKey", i)
			}
			if prior, ok := seen[key]; ok && (prior || imported) {
				return fmt.Errorf("fishRoster[%d] repeats imported fish %s", i, key)
			}
			seen[key] = imported
		}
		travel, _ := data["travel"].(map[string]any)
		if travel["mode"] == "independent" {
			water, _ := data["waterRuntime"].(map[string]any)
			zones, _ := water["zones"].([]any)
			for index, raw := range zones {
				zone, _ := raw.(map[string]any)
				weights, _ := zone["weights"].(map[string]any)
				for key, w := range weights {
					if !strings.HasPrefix(key, "@") {
						continue
					}
					id := aliases[key]
					if _, duplicate := weights[id]; id == "" || duplicate {
						return fmt.Errorf("zones[%d] unknown, ambiguous or repeated fish %q", index, key)
					}
					weights[id] = w
					delete(weights, key)
				}
			}
		}
	}
	normalized, err := json.Marshal(data)
	entry.Data = normalized
	return err
}

// Resolve only item names declared by this package. Keep the original purchase
// key even when the author used the item reference as the row's only ID.
func resolveShopItems(raw json.RawMessage, local map[string]string) (json.RawMessage, error) {
	var data map[string]any
	if err := json.Unmarshal(raw, &data); err != nil {
		return nil, err
	}
	items, _ := data["items"].([]any)
	for _, value := range items {
		row, _ := value.(map[string]any)
		// Leave malformed IDs for the normal shelf validator.
		id, ok := row["id"].(string)
		if !ok && row["id"] != nil {
			continue
		}
		for _, field := range []string{"itemId", "systemId", "id"} {
			key, ok := row[field].(string)
			if !ok && row[field] != nil {
				break
			}
			key = strings.TrimSpace(key)
			if key == "" {
				continue
			}
			if target, found := local[key]; found {
				if strings.TrimSpace(id) == "" {
					row["id"] = key
				}
				if field == "id" {
					field = "itemId"
				}
				row[field] = target
			}
			break
		}
	}
	return json.Marshal(data)
}

func resolveSystemID(owner, value string) (string, error) {
	return ofcmcontent.ResolveSystemID(owner, value)
}

func parseItem(owner string, entry rawContentEntry) (ofcmcontent.ItemDefinition, error) {
	if entry.CategoryID <= 0 || entry.CategoryID > 256 {
		return ofcmcontent.ItemDefinition{}, fmt.Errorf("item %s has invalid categoryId", entry.ID)
	}
	if entry.NumericID < 0 {
		return ofcmcontent.ItemDefinition{}, fmt.Errorf("item %s has invalid numericId", entry.ID)
	}
	// NormalizeItems validates these bytes after all files have been read.
	// A null attribute block in a legacy package means no overrides.
	if string(entry.ServerAttributes) == "null" {
		entry.ServerAttributes = nil
	}
	assets := make([]string, 0, len(entry.AssetIDs))
	for _, asset := range entry.AssetIDs {
		asset = strings.TrimSpace(asset)
		if asset != "" {
			assets = append(assets, asset)
		}
	}
	systemID, err := resolveSystemID(owner, entry.SystemID)
	if err != nil {
		return ofcmcontent.ItemDefinition{}, err
	}
	template, err := resolveSystemID(owner, entry.TemplateSystemID)
	if err != nil {
		return ofcmcontent.ItemDefinition{}, err
	}
	return ofcmcontent.ItemDefinition{
		ID: entry.ID, SystemID: systemID, DisplayName: entry.DisplayName,
		// Package IDs are hints from legacy tools. Only the live catalog can bind numbers.
		Kind: entry.Kind, CategoryID: entry.CategoryID, NumericID: 0,
		ConfigType: entry.ConfigType, ConfigFields: normalizedStringMap(entry.ConfigFields),
		ServerAttributes: entry.ServerAttributes, AssetIDs: assets, TemplateSystemID: template,
	}, nil
}

func itemProperties(item ofcmcontent.ItemDefinition) map[string]string {
	properties := map[string]string{
		"systemId":         item.SystemID,
		"categoryId":       strconv.FormatInt(item.CategoryID, 10),
		"configType":       item.ConfigType,
		"numericId":        strconv.FormatInt(item.NumericID, 10),
		"templateSystemId": item.TemplateSystemID,
	}
	for key, value := range item.ConfigFields {
		properties["config."+key] = value
	}
	return properties
}

func normalizedStringMap(values map[string]string) map[string]string {
	out := make(map[string]string, len(values))
	for key, value := range values {
		key = strings.TrimSpace(key)
		if key != "" {
			out[key] = strings.TrimSpace(value)
		}
	}
	return out
}

func normalizeObject(value json.RawMessage) (json.RawMessage, error) {
	if len(value) == 0 || string(value) == "null" {
		return json.RawMessage("{}"), nil
	}
	var object map[string]any
	if err := json.Unmarshal(value, &object); err != nil || object == nil {
		return nil, fmt.Errorf("JSON object required")
	}
	normalized, err := json.Marshal(object)
	if err != nil {
		return nil, err
	}
	return normalized, nil
}

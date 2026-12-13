package ofcmmod

import (
	"crypto/sha256"
	"encoding/json"
	"fmt"
	"os"
	"sort"
	"strconv"
	"strings"

	"rf4server/internal/ofcmcontent"
)

type PackageContent struct {
	Definitions []ofcmcontent.ContentDefinition
	Items       []ofcmcontent.ItemDefinition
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
		for _, raw := range file.Content {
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

			if strings.EqualFold(header.Kind, "item") && entry.SystemID != "" {
				item, err := parseItem(manifest.ID, entry)
				if err != nil {
					return PackageContent{}, err
				}
				items = append(items, item)
				entry.Properties = itemProperties(item)
			} else if strings.EqualFold(header.Kind, "item") {
				return PackageContent{}, fmt.Errorf("item content %s requires systemId", header.ID)
			}

			definitions = append(definitions, ofcmcontent.ContentDefinition{
				ID: header.ID, OwnerModID: manifest.ID, Kind: header.Kind,
				DisplayName: header.DisplayName, Properties: entry.Properties, Data: entry.Data,
			})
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
	return PackageContent{Definitions: normalizedDefinitions, Items: normalizedItems}, nil
}

func resolveSystemID(owner, value string) (string, error) {
	value = strings.TrimSpace(value)
	if !strings.HasPrefix(value, "@") {
		return value, nil
	}
	local := value[1:]
	if len(local) < 1 || len(local) > 74 || strings.Trim(local, "abcdefghijklmnopqrstuvwxyz0123456789_") != "" {
		return "", fmt.Errorf("invalid local item systemId %q", value)
	}
	hash := sha256.Sum256([]byte(owner))
	return fmt.Sprintf("ofcm_%x_%s", hash[:8], local), nil
}

func parseItem(owner string, entry rawContentEntry) (ofcmcontent.ItemDefinition, error) {
	if entry.CategoryID <= 0 || entry.CategoryID > 256 {
		return ofcmcontent.ItemDefinition{}, fmt.Errorf("item %s has invalid categoryId", entry.ID)
	}
	if entry.NumericID < 0 {
		return ofcmcontent.ItemDefinition{}, fmt.Errorf("item %s has invalid numericId", entry.ID)
	}
	attrs, err := normalizeObject(entry.ServerAttributes)
	if err != nil {
		return ofcmcontent.ItemDefinition{}, fmt.Errorf("item %s serverAttributes: %w", entry.ID, err)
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
		ServerAttributes: attrs, AssetIDs: assets, TemplateSystemID: template,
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

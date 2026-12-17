package store

import (
	"regexp"
	"slices"
	"strings"
)

// Classification belongs to OFCM. Pack labels are for search only. A tag
// cannot turn an arbitrary item into a rod, a ticket, or a new permission.
type listingClass struct {
	name, counter string
}

// Only plain purchasable goods are classified here. Tickets, vehicle leases
// and other entitlements require their own delivery and settlement adapters.
var listingClasses = map[int]listingClass{
	3:  {"tackle.rod", "fishing"},
	6:  {"tackle.reel", "fishing"},
	26: {"consumable.food", "food"},
	41: {"utility.tool", "tools"},
	42: {"utility.tool", "tools"},
}

const fishClass = "species.fish"

type PlacementFilter struct {
	Accepts []string `json:"accepts"`
	Tags    []string `json:"tags"`
}

var placementTag = regexp.MustCompile(`^[a-z][a-z0-9_.-]{0,31}:[a-z0-9][a-z0-9_.-]{0,47}$`)

func normalizedTags(values []string) []string {
	tags := []string{}
	for _, v := range values {
		tag := strings.TrimSpace(v)
		if !placementTag.MatchString(tag) {
			continue
		}
		if len(tags) < 16 && !slices.Contains(tags, tag) {
			tags = append(tags, tag)
		}
	}
	slices.Sort(tags)
	return tags
}

func outletClasses(counter string, filter PlacementFilter) []string {
	var classes []string
	add := func(class string) {
		if (filter.Accepts == nil || slices.Contains(filter.Accepts, class)) && !slices.Contains(classes, class) {
			classes = append(classes, class)
		}
	}
	if counter == "zone" {
		add(fishClass)
	} else {
		for _, typ := range listingClasses {
			if typ.counter == counter {
				add(typ.name)
			}
		}
	}
	slices.Sort(classes)
	return classes
}

func (b Outlet) accepts(a Supply) bool {
	return b.Kind == a.Kind && slices.Contains(b.Classes, a.Class)
}

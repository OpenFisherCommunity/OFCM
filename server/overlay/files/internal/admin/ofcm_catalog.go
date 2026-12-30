package admin

// Keep RF4SS's ID, localized name and translation matches together so that
// group and complete_only filters still apply to both sources.
func ofcmCatalogSearch(stock, query, pattern string) string {
	// Older hosts wrap the raw query in %. Newer hosts also escape %, _ and
	// backslash. Only enable ESCAPE when the host actually escaped the pattern;
	// otherwise a literal backslash on older hosts would change meaning.
	if pattern != "%"+query+"%" {
		return "(" + stock + ` OR d.display_name LIKE ? ESCAPE '\')`
	}
	return "(" + stock + " OR d.display_name LIKE ?)"
}

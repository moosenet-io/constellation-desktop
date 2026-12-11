package systray

// MenuID exposes the immutable native identity for a semantic migration binding.
// It does not change Snapshot or the public node-menu JSON shape.
func MenuID(m *MenuItem) uint32 {
	if m == nil {
		return 0
	}
	return m.id
}

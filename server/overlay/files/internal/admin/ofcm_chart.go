package admin

import (
	"encoding/binary"
	"encoding/json"
	"image"
	"image/color"
	"image/png"
	"net/http"
	"net/url"
	"rf4server/internal/store"
)

type ofcmGrid struct {
	X, Z, Step    float64
	Width, Height int
	DepthCM       []byte
}
type ofcmChart struct {
	WaterRuntime struct {
		Grid     ofcmGrid
		DryRects []struct{ X, Z, SX, SZ float64 }
	}
	PointsOfInterest []struct {
		Position []float64
		Kind     string
	}
}

func chartFor(w *store.OFCMAdminWater) (ofcmChart, bool) {
	var d ofcmChart
	if json.Unmarshal(w.Data, &d) != nil {
		return d, false
	}
	g := d.WaterRuntime.Grid
	return d, g.Step > 0 && g.Step <= 100 && g.Width >= 2 && g.Height >= 2 && g.Width <= 1025 && g.Height <= 1025 && len(g.DepthCM) == 2*g.Width*g.Height
}
func installedArea(w *store.OFCMAdminWater) *fishAreaRow {
	row := &fishAreaRow{Loc: w.Loc, Level: w.Level, DisplayName: w.Name, FishCount: int64(len(w.Roster)), MapKind: "none"}
	if chart, ok := chartFor(w); ok {
		g := chart.WaterRuntime.Grid
		row.MapKind = "grid"
		row.Texture = "api/fish/ofcm-chart?loc=" + url.QueryEscape(w.Loc)
		row.Calibration = &fishAreaCalibration{OriginX: g.X, OriginZ: g.Z, Size: float64(max(g.Width, g.Height)-1) * g.Step,
			Paper: &fishAreaPaper{Scale: float32(3 / g.Step), Width: float64(3 * (g.Width - 1)), Height: float64(3 * (g.Height - 1))}}
	}
	return row
}

// No bundle decompression, user-supplied file paths or client installation needed.
func (s *Server) handleOFCMChart(w http.ResponseWriter, r *http.Request) {
	loc := r.URL.Query().Get("loc")
	if loc == "" {
		http.NotFound(w, r)
		return
	}
	waters, err := s.db.OFCMAdminWaters(r.Context(), loc)
	if err != nil {
		httpError(w, 500, err)
		return
	}
	if len(waters) != 1 {
		http.NotFound(w, r)
		return
	}
	d, ok := chartFor(waters[0])
	if !ok {
		http.NotFound(w, r)
		return
	}
	g := d.WaterRuntime.Grid
	width, height := 3*(g.Width-1), 3*(g.Height-1)
	img := image.NewRGBA(image.Rect(0, 0, width, height))
	for y := 0; y < height; y++ {
		for x := 0; x < width; x++ {
			n := 2 * (((height-y+1)/3)*g.Width + (x+1)/3)
			cm := int(int16(binary.LittleEndian.Uint16(g.DepthCM[n:])))
			c := color.RGBA{179, 191, 146, 255}
			if cm > 0 {
				depth := min(135, cm/5)
				c = color.RGBA{uint8(184 - depth), uint8(222 - depth*2/3), uint8(221 - depth/2), 255}
			}
			img.SetRGBA(x, y, c)
		}
	}
	for _, rect := range d.WaterRuntime.DryRects {
		cx, cy := int(3*(rect.X-g.X)/g.Step), height-int(3*(rect.Z-g.Z)/g.Step)
		a, b := max(1, int(1.5*rect.SX/g.Step)), max(1, int(1.5*rect.SZ/g.Step))
		for x := max(0, cx-a); x <= min(width-1, cx+a); x++ {
			for y := max(0, cy-b); y <= min(height-1, cy+b); y++ {
				img.SetRGBA(x, y, color.RGBA{204, 170, 110, 255})
			}
		}
	}
	for _, p := range d.PointsOfInterest {
		if len(p.Position) != 3 {
			continue
		}
		x, y := int(3*(p.Position[0]-g.X)/g.Step), height-int(3*(p.Position[2]-g.Z)/g.Step)
		c := color.RGBA{159, 65, 39, 255}
		if p.Kind != "spawn" {
			c = color.RGBA{57, 61, 49, 255}
		}
		for i := -2; i <= 2; i++ {
			for j := -2; j <= 2; j++ {
				if i*i+j*j <= 5 {
					img.SetRGBA(x+i, y+j, c)
				}
			}
		}
	}
	w.Header().Set("Cache-Control", "no-store")
	w.Header().Set("Content-Type", "image/png")
	_ = png.Encode(w, img)
}

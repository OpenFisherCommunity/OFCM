package ofcmgateway

import (
	"archive/zip"
	"crypto/sha256"
	"encoding/hex"
	"fmt"
	"io"
	"net/http"
	"os"
	"path"
	"path/filepath"
	"strings"
	"time"

	"rf4server/internal/ofcmmod"
	"rf4server/internal/ofcmsigning"
)

const (
	maxOfcmPackageBytes        = 1 << 30
	maxOfcmPackageUncompressed = 2 << 30
	maxOfcmPackageEntries      = 8192
)

type adminInstallResponse struct {
	OK              bool   `json:"ok"`
	ModID           string `json:"modId"`
	Version         string `json:"version"`
	Directory       string `json:"directory"`
	SHA256          string `json:"sha256"`
	Overwritten     bool   `json:"overwritten"`
	RestartRequired bool   `json:"restartRequired"`
	SignatureState  string `json:"signatureState"`
	PublisherID     string `json:"publisherId,omitempty"`
	SignerKeyID     string `json:"signerKeyId,omitempty"`
}

func (h *Handler) handleAdminModInstall(w http.ResponseWriter, r *http.Request) {
	modsDir := strings.TrimSpace(h.cfg.ModsDirectory)
	if modsDir == "" {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "mods_directory_not_configured"})
		return
	}
	absoluteModsDir, err := filepath.Abs(modsDir)
	if err != nil {
		writeOfcmJSON(w, http.StatusInternalServerError, map[string]any{"error": "mods_directory_invalid"})
		return
	}
	if err := os.MkdirAll(absoluteModsDir, 0o755); err != nil {
		writeOfcmJSON(w, http.StatusInternalServerError, map[string]any{"error": "mods_directory_unavailable"})
		return
	}

	r.Body = http.MaxBytesReader(w, r.Body, maxOfcmPackageBytes+(1<<20))
	stageDir, err := os.MkdirTemp(absoluteModsDir, ".ofcm-install-*")
	if err != nil {
		writeOfcmJSON(w, http.StatusInternalServerError, map[string]any{"error": "install_stage_failed"})
		return
	}
	defer os.RemoveAll(stageDir)
	zipPath := filepath.Join(stageDir, "package.zip")
	hash, overwrite, err := receivePackage(r, zipPath, maxOfcmPackageBytes)
	if err != nil {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "invalid_package_upload", "detail": err.Error()})
		return
	}
	if hash == "" {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "package_file_required"})
		return
	}
	extractDir := filepath.Join(stageDir, "extract")
	if err := os.MkdirAll(extractDir, 0o755); err != nil {
		writeOfcmJSON(w, http.StatusInternalServerError, map[string]any{"error": "install_stage_failed"})
		return
	}
	if err := extractOfcmPackage(zipPath, extractDir); err != nil {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "invalid_package", "detail": err.Error()})
		return
	}
	scan, err := ofcmmod.Scan(extractDir, h.modScanOptions())
	if err != nil {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "package_scan_failed", "detail": err.Error()})
		return
	}
	if len(scan.Packages) != 1 {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{
			"error": "package_must_contain_exactly_one_mod", "count": len(scan.Packages),
		})
		return
	}
	pkg := scan.Packages[0]
	trust, err := ofcmsigning.LoadTrustStore(filepath.Join(absoluteModsDir, ".ofcm-trust.json"))
	if err != nil {
		writeOfcmJSON(w, http.StatusInternalServerError, map[string]any{"error": "trust_store_invalid", "detail": err.Error()})
		return
	}
	signature, err := ofcmsigning.VerifyDirectory(pkg.Manifest.Directory, trust)
	if err != nil {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "invalid_package_signature", "detail": err.Error()})
		return
	}
	modID := strings.TrimSpace(pkg.Manifest.ID)
	if modID == "" {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "package_mod_id_missing"})
		return
	}
	targetDir := filepath.Join(absoluteModsDir, modID)
	if !pathWithin(absoluteModsDir, targetDir) {
		writeOfcmJSON(w, http.StatusBadRequest, map[string]any{"error": "package_mod_id_invalid"})
		return
	}
	if _, statErr := os.Stat(targetDir); statErr == nil && !overwrite {
		writeOfcmJSON(w, http.StatusConflict, map[string]any{"error": "mod_already_installed", "modId": modID})
		return
	} else if statErr != nil && !os.IsNotExist(statErr) {
		writeOfcmJSON(w, http.StatusInternalServerError, map[string]any{"error": "mod_target_unavailable"})
		return
	}

	overwritten, err := installPackageDirectory(pkg.Manifest.Directory, targetDir, absoluteModsDir)
	if err != nil {
		writeOfcmJSON(w, http.StatusInternalServerError, map[string]any{"error": "mod_install_failed", "detail": err.Error()})
		return
	}
	_ = h.db.db.AuditLogWrite(r.Context(), "local-admin", "ofcm_mod_install", modID,
		fmt.Sprintf("version=%s sha256=%s overwrite=%t directory=%s", pkg.Manifest.Version, hash, overwritten, targetDir))
	h.markModsChanged()
	writeOfcmJSON(w, http.StatusOK, adminInstallResponse{
		OK: true, ModID: modID, Version: pkg.Manifest.Version, Directory: targetDir,
		SHA256: hash, Overwritten: overwritten, RestartRequired: true,
		SignatureState: signature.State, PublisherID: signature.PublisherID, SignerKeyID: signature.KeyID,
	})
}

// Stream the file directly into the private install stage. The HTTP envelope
// has its own budget so a ZIP exactly at the published limit still fits.
func receivePackage(r *http.Request, dest string, limit int64) (string, bool, error) {
	form, err := r.MultipartReader()
	if err != nil {
		return "", false, err
	}
	var digest string
	overwrite := r.URL.Query().Get("overwrite")
	seenOverwrite := false
	for {
		part, err := form.NextPart()
		if err == io.EOF {
			break
		}
		if err != nil {
			return "", false, err
		}
		switch part.FormName() {
		case "package":
			if digest != "" || part.FileName() == "" {
				return "", false, fmt.Errorf("expected exactly one package file")
			}
			file, err := os.OpenFile(dest, os.O_CREATE|os.O_EXCL|os.O_WRONLY, 0o600)
			if err != nil {
				return "", false, err
			}
			sum := sha256.New()
			n, copyErr := io.Copy(io.MultiWriter(file, sum), io.LimitReader(part, limit+1))
			closeErr := file.Close()
			if copyErr != nil {
				return "", false, copyErr
			}
			if closeErr != nil {
				return "", false, closeErr
			}
			if n > limit {
				return "", false, fmt.Errorf("package exceeds %d bytes", limit)
			}
			digest = hex.EncodeToString(sum.Sum(nil))
		case "overwrite":
			if seenOverwrite || part.FileName() != "" {
				return "", false, fmt.Errorf("invalid overwrite field")
			}
			field, err := io.ReadAll(io.LimitReader(part, 33))
			if err != nil || len(field) > 32 {
				return "", false, fmt.Errorf("invalid overwrite field")
			}
			seenOverwrite = true
			overwrite = strings.TrimSpace(string(field))
		default:
			return "", false, fmt.Errorf("unexpected form field")
		}
	}
	return digest, strings.EqualFold(overwrite, "true") || overwrite == "1", nil
}

func extractOfcmPackage(zipPath, destination string) error {
	archive, err := zip.OpenReader(zipPath)
	if err != nil {
		return fmt.Errorf("open zip: %w", err)
	}
	defer archive.Close()
	if len(archive.File) == 0 || len(archive.File) > maxOfcmPackageEntries {
		return fmt.Errorf("zip entry count invalid")
	}
	var total uint64
	for _, entry := range archive.File {
		cleanName := path.Clean(strings.ReplaceAll(entry.Name, "\\", "/"))
		if cleanName == "." {
			continue
		}
		if strings.HasPrefix(cleanName, "../") || path.IsAbs(cleanName) || strings.Contains(cleanName, ":") {
			return fmt.Errorf("unsafe zip path: %s", entry.Name)
		}
		if entry.Mode()&os.ModeSymlink != 0 {
			return fmt.Errorf("zip symlinks are not allowed: %s", entry.Name)
		}
		target := filepath.Join(destination, filepath.FromSlash(cleanName))
		if !pathWithin(destination, target) {
			return fmt.Errorf("zip path escapes staging directory: %s", entry.Name)
		}
		if entry.FileInfo().IsDir() {
			if err := os.MkdirAll(target, 0o755); err != nil {
				return err
			}
			continue
		}
		if entry.UncompressedSize64 > maxOfcmPackageUncompressed-total {
			return fmt.Errorf("uncompressed package exceeds %d bytes", maxOfcmPackageUncompressed)
		}
		total += entry.UncompressedSize64
		if err := os.MkdirAll(filepath.Dir(target), 0o755); err != nil {
			return err
		}
		reader, err := entry.Open()
		if err != nil {
			return err
		}
		writer, err := os.OpenFile(target, os.O_CREATE|os.O_EXCL|os.O_WRONLY, 0o644)
		if err != nil {
			reader.Close()
			return err
		}
		_, copyErr := io.Copy(writer, io.LimitReader(reader, int64(entry.UncompressedSize64)+1))
		reader.Close()
		closeErr := writer.Close()
		if copyErr != nil {
			return copyErr
		}
		if closeErr != nil {
			return closeErr
		}
	}
	return nil
}

func installPackageDirectory(sourceDir, targetDir, modsDir string) (bool, error) {
	sourceDir, err := filepath.Abs(sourceDir)
	if err != nil {
		return false, err
	}
	if !pathWithin(modsDir, sourceDir) {
		return false, fmt.Errorf("package source outside staging directory")
	}
	if _, err := os.Stat(targetDir); os.IsNotExist(err) {
		return false, os.Rename(sourceDir, targetDir)
	} else if err != nil {
		return false, err
	}

	backupDir := filepath.Join(modsDir, fmt.Sprintf(".ofcm-replaced-%s-%d", filepath.Base(targetDir), time.Now().UnixNano()))
	if err := os.Rename(targetDir, backupDir); err != nil {
		return false, err
	}
	if err := os.Rename(sourceDir, targetDir); err != nil {
		_ = os.Rename(backupDir, targetDir)
		return false, err
	}
	if err := os.RemoveAll(backupDir); err != nil {
		return true, fmt.Errorf("installed but failed to remove backup: %w", err)
	}
	return true, nil
}

func pathWithin(root, candidate string) bool {
	root = filepath.Clean(root)
	candidate = filepath.Clean(candidate)
	relative, err := filepath.Rel(root, candidate)
	if err != nil {
		return false
	}
	return relative != ".." && !strings.HasPrefix(relative, ".."+string(os.PathSeparator)) && !filepath.IsAbs(relative)
}

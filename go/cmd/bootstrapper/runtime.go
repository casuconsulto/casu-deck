package main

import (
	"archive/zip"
	"crypto/sha512"
	"encoding/hex"
	"fmt"
	"io"
	"net/http"
	"os"
	"path/filepath"
	"sort"
	"strconv"
	"strings"
	"time"
)

// the shell targets net8.0-windows (wpf + winforms), so
// it needs Microsoft.WindowsDesktop.App 8.x (which
// carries Microsoft.NETCore.App with it). roll-forward
// default is Minor: any 8.x >= 8.0.0 satisfies, 9.x
// does not. bump the pin deliberately when microsoft
// ships a servicing release worth taking; the hash is
// the official one from
// dotnetcli.azureedge.net/dotnet/release-metadata/8.0/
// releases.json (verified dec 26 2026).
const (
	runtimeMajor   = 8
	runtimePin     = "8.0.34"
	runtimeZipURL  = "https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/" +
		runtimePin + "/windowsdesktop-runtime-" +
		runtimePin + "-win-x64.zip"
	runtimeZipSHA512 = "e2d06ff86f9bac6a72e0c624364f400f53d0361220d926db59baeffddc8e9483c4f80cf8eaebd5dc836e07a1d72293c7a75ec2adbf90c33957efe7771f5c2558"
)

const (
	sourceEnv    = "DOTNET_ROOT"
	sourceLocal  = "local install"
	sourceSystem = "system"
)

// candidateRoots in search order. env is injectable for
// tests. the local install beside the exe outranks the
// system roots: if we installed it, it is the known-good
// pinned version, and a half-removed system runtime
// cannot shadow it.
func candidateRoots(exeDir string, getenv func(string) string) []struct {
	Root, Source string
} {
	var out []struct{ Root, Source string }
	add := func(root, source string) {
		if root != "" {
			out = append(out, struct{ Root, Source string }{root, source})
		}
	}
	add(getenv("DOTNET_ROOT"), sourceEnv)
	add(filepath.Join(exeDir, localRuntimeDirName), sourceLocal)
	if pf := getenv("ProgramFiles"); pf != "" {
		add(filepath.Join(pf, "dotnet"), sourceSystem)
	}
	if local := getenv("LOCALAPPDATA"); local != "" {
		// dotnet-install.ps1 per-user default
		add(filepath.Join(local, "Microsoft", "dotnet"), sourceSystem)
	}
	if home := getenv("USERPROFILE"); home != "" {
		add(filepath.Join(home, ".dotnet"), sourceSystem)
	}
	return out
}

// runtimeVersionAt: highest usable windowsdesktop
// version under root, "" if none. usable = 8.x dir with
// the framework dll present (a bare version dir left by
// an interrupted extract must not count) and hostfxr at
// the root (the apphost needs it to resolve anything).
func runtimeVersionAt(root string) string {
	if _, err := os.Stat(filepath.Join(root, "hostfxr.dll")); err != nil {
		return ""
	}
	entries, err := os.ReadDir(filepath.Join(
		root, "shared", "Microsoft.WindowsDesktop.App"))
	if err != nil {
		return ""
	}
	var versions []string
	for _, e := range entries {
		if e.IsDir() && usableVersion(e.Name()) {
			dll := filepath.Join(root, "shared",
				"Microsoft.WindowsDesktop.App", e.Name(),
				"Microsoft.WindowsDesktop.App.dll")
			if _, err := os.Stat(dll); err == nil {
				versions = append(versions, e.Name())
			}
		}
	}
	if len(versions) == 0 {
		return ""
	}
	sort.Slice(versions, func(i, j int) bool {
		return versionLess(versions[j], versions[i])
	})
	return versions[0]
}

func usableVersion(v string) bool {
	parts := strings.Split(v, ".")
	if len(parts) < 2 {
		return false
	}
	major, err := strconv.Atoi(parts[0])
	return err == nil && major == runtimeMajor
}

func versionLess(a, b string) bool {
	pa, pb := strings.Split(a, "."), strings.Split(b, ".")
	for i := 0; i < len(pa) && i < len(pb); i++ {
		na, _ := strconv.Atoi(pa[i])
		nb, _ := strconv.Atoi(pb[i])
		if na != nb {
			return na < nb
		}
	}
	return len(pa) < len(pb)
}

// ensureRuntime: find, else install locally beside the
// exe. returns the root to launch against + where it
// came from.
func ensureRuntime(exeDir string) (string, string, error) {
	for _, c := range candidateRoots(exeDir, os.Getenv) {
		if v := runtimeVersionAt(c.Root); v != "" {
			return c.Root, c.Source + " " + v, nil
		}
	}
	local := filepath.Join(exeDir, localRuntimeDirName)
	logLine(exeDir, "no .net "+strconv.Itoa(runtimeMajor)+
		" desktop runtime found; installing "+
		runtimePin+" locally to "+local+
		" (one time, ~37mb, no admin)")
	if err := installLocalRuntime(exeDir, local); err != nil {
		return "", "", err
	}
	if v := runtimeVersionAt(local); v == "" {
		return "", "", fmt.Errorf(
			"local runtime install at %s did not verify", local)
	}
	logLine(exeDir, "local runtime "+runtimePin+" installed")
	return local, sourceLocal + " " + runtimePin, nil
}

// installLocalRuntime downloads the pinned zip,
// sha512-verifies, extracts to a pid-unique sibling and
// renames into place. a concurrent bootstrapper doing
// the same thing loses the rename and uses the winner's
// install -- never a half-extracted tree.
func installLocalRuntime(exeDir, local string) error {
	tmpZip := filepath.Join(exeDir,
		".dotnet-runtime-"+strconv.Itoa(os.Getpid())+".zip")
	defer os.Remove(tmpZip)
	if err := downloadVerified(runtimeZipURL,
		runtimeZipSHA512, tmpZip); err != nil {
		return err
	}
	staging := local + ".tmp-" + strconv.Itoa(os.Getpid())
	defer os.RemoveAll(staging)
	if err := extractZip(tmpZip, staging); err != nil {
		return err
	}
	if err := os.Rename(staging, local); err != nil {
		if runtimeVersionAt(local) != "" {
			return nil // another launcher won; use theirs
		}
		return fmt.Errorf("moving runtime into place: %w", err)
	}
	return nil
}

func downloadVerified(url, wantSHA512, dst string) error {
	client := &http.Client{Timeout: 10 * time.Minute}
	resp, err := client.Get(url)
	if err != nil {
		return fmt.Errorf("downloading runtime: %w", err)
	}
	defer resp.Body.Close()
	if resp.StatusCode != http.StatusOK {
		return fmt.Errorf("downloading runtime: %s", resp.Status)
	}
	f, err := os.Create(dst)
	if err != nil {
		return err
	}
	h := sha512.New()
	_, copyErr := io.Copy(io.MultiWriter(f, h), resp.Body)
	closeErr := f.Close()
	if copyErr != nil {
		return fmt.Errorf("downloading runtime: %w", copyErr)
	}
	if closeErr != nil {
		return closeErr
	}
	got := hex.EncodeToString(h.Sum(nil))
	if !strings.EqualFold(got, wantSHA512) {
		return fmt.Errorf(
			"runtime zip sha512 mismatch (got %s…); refusing", got[:16])
	}
	return nil
}

// extractZip with zip-slip guard: every entry must land
// under dst.
func extractZip(zipPath, dst string) error {
	r, err := zip.OpenReader(zipPath)
	if err != nil {
		return err
	}
	defer r.Close()
	cleanDst := filepath.Clean(dst)
	for _, entry := range r.File {
		target := filepath.Join(cleanDst, entry.Name)
		if target != cleanDst && !strings.HasPrefix(
			target, cleanDst+string(os.PathSeparator)) {
			return fmt.Errorf("runtime zip entry escapes: %s",
				entry.Name)
		}
		if entry.FileInfo().IsDir() {
			if err := os.MkdirAll(target, 0o755); err != nil {
				return err
			}
			continue
		}
		if err := os.MkdirAll(
			filepath.Dir(target), 0o755); err != nil {
			return err
		}
		rc, err := entry.Open()
		if err != nil {
			return err
		}
		out, err := os.OpenFile(target,
			os.O_CREATE|os.O_TRUNC|os.O_WRONLY, 0o644)
		if err != nil {
			rc.Close()
			return err
		}
		_, copyErr := io.Copy(out, rc)
		closeErr := out.Close()
		rc.Close()
		if copyErr != nil {
			return copyErr
		}
		if closeErr != nil {
			return closeErr
		}
	}
	return nil
}

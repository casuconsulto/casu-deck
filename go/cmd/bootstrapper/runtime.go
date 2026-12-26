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
// it needs Microsoft.WindowsDesktop.App 8.x AND
// Microsoft.NETCore.App 8.x. roll-forward default is
// Minor: any 8.x >= 8.0.0 satisfies, 9.x does not.
// bump the pin deliberately when microsoft ships a
// servicing release worth taking; the hashes are the
// official ones from
// dotnetcli.azureedge.net/dotnet/release-metadata/8.0/
// releases.json (verified dec 26 2026).
//
// the windowsdesktop zip alone is NOT a runtime root:
// it carries only shared/Microsoft.WindowsDesktop.App
// (282 entries, verified against the pinned zip dec 26
// 2026) -- no hostfxr, no NETCore.App. the first cut
// installed just that zip and then verified for a
// root-level hostfxr.dll that no zip lays down, so
// verify could never pass, the half-root stayed beside
// the exe, and every retry died renaming onto it
// (access denied). a usable local root is both zips
// extracted into one tree: base runtime (dotnet.exe,
// host/fxr/<v>/hostfxr.dll, shared/NETCore.App) plus
// windowsdesktop (shared/WindowsDesktop.App).
const (
	runtimeMajor = 8
	runtimePin   = "8.0.34"
)

var runtimeZips = []struct{ Name, URL, SHA512 string }{
	{
		"dotnet-runtime",
		"https://builds.dotnet.microsoft.com/dotnet/Runtime/" +
			runtimePin + "/dotnet-runtime-" +
			runtimePin + "-win-x64.zip",
		"d86d165a29dcdb71df23dd150a3fc5db6386fa55da5cb18c0c22889a0dab5071a3a2d852572e6cebfecf12b489870ac76243ae35665a746ed5b1011e7c68979d",
	},
	{
		"windowsdesktop-runtime",
		"https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/" +
			runtimePin + "/windowsdesktop-runtime-" +
			runtimePin + "-win-x64.zip",
		"e2d06ff86f9bac6a72e0c624364f400f53d0361220d926db59baeffddc8e9483c4f80cf8eaebd5dc836e07a1d72293c7a75ec2adbf90c33957efe7771f5c2558",
	},
}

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
// version under root, "" if none. usable = an 8.x
// windowsdesktop dir with its framework dll present
// AND an 8.x netcore dir with its core dll present
// (bare version dirs left by an interrupted extract
// must not count, and windowsdesktop without netcore
// cannot run anything). no hostfxr check: it lives at
// host/fxr/<v>/hostfxr.dll in a real root, never at
// the root itself, and the single-file shell apphost
// carries its own.
func runtimeVersionAt(root string) string {
	if frameworkVersionAt(root, "Microsoft.NETCore.App",
		"System.Private.CoreLib.dll") == "" {
		return ""
	}
	return frameworkVersionAt(root,
		"Microsoft.WindowsDesktop.App",
		"Microsoft.WindowsDesktop.App.dll")
}

func frameworkVersionAt(root, framework, dll string) string {
	entries, err := os.ReadDir(filepath.Join(
		root, "shared", framework))
	if err != nil {
		return ""
	}
	var versions []string
	for _, e := range entries {
		if e.IsDir() && usableVersion(e.Name()) {
			p := filepath.Join(root, "shared",
				framework, e.Name(), dll)
			if _, err := os.Stat(p); err == nil {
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
		" (one time, ~70mb, no admin)")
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

// installLocalRuntime downloads the pinned zips,
// sha512-verifies each, extracts both into a pid-unique
// staging sibling, verifies the staged tree, then
// renames into place. a concurrent bootstrapper doing
// the same thing loses the rename and uses the winner's
// install -- never a half-extracted tree.
func installLocalRuntime(exeDir, local string) error {
	staging := local + ".tmp-" + strconv.Itoa(os.Getpid())
	defer os.RemoveAll(staging)
	for _, z := range runtimeZips {
		tmpZip := filepath.Join(exeDir,
			"."+z.Name+"-"+strconv.Itoa(os.Getpid())+".zip")
		err := downloadVerified(z.URL, z.SHA512, tmpZip)
		if err == nil {
			err = extractZip(tmpZip, staging)
		}
		os.Remove(tmpZip)
		if err != nil {
			return err
		}
	}
	if v := runtimeVersionAt(staging); v == "" {
		return fmt.Errorf(
			"staged runtime at %s did not verify", staging)
	}
	return moveRuntimeIntoPlace(staging, local)
}

// moveRuntimeIntoPlace renames the verified staging
// tree onto local. an existing local that verifies is
// a concurrent winner's install: use it. an existing
// local that does not verify is a partial tree from an
// interrupted or broken earlier install (dec 26 2026:
// the windowsdesktop-only half-root) -- it is ours,
// beside our exe, and renaming onto a non-empty dir is
// access-denied on windows, so clear it and retry
// instead of failing every launch forever.
func moveRuntimeIntoPlace(staging, local string) error {
	if _, err := os.Stat(local); err == nil {
		if runtimeVersionAt(local) != "" {
			return nil // another launcher won; use theirs
		}
		if err := os.RemoveAll(local); err != nil {
			return fmt.Errorf(
				"clearing partial runtime at %s: %w",
				local, err)
		}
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

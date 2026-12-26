package main

import (
	"archive/zip"
	"os"
	"path/filepath"
	"strings"
	"testing"
)

func fakeRuntime(t *testing.T, root string, versions ...string) {
	t.Helper()
	if err := os.MkdirAll(root, 0o755); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(filepath.Join(root, "hostfxr.dll"),
		[]byte("x"), 0o644); err != nil {
		t.Fatal(err)
	}
	for _, v := range versions {
		dir := filepath.Join(root, "shared",
			"Microsoft.WindowsDesktop.App", v)
		if err := os.MkdirAll(dir, 0o755); err != nil {
			t.Fatal(err)
		}
		if err := os.WriteFile(filepath.Join(dir,
			"Microsoft.WindowsDesktop.App.dll"),
			[]byte("x"), 0o644); err != nil {
			t.Fatal(err)
		}
	}
}

func TestRuntimeVersionAt(t *testing.T) {
	root := t.TempDir()
	if got := runtimeVersionAt(root); got != "" {
		t.Fatalf("empty root: got %q", got)
	}
	// 9.x alone does not satisfy a net8.0 app
	// (roll-forward Minor); highest 8.x wins.
	fakeRuntime(t, root, "9.0.1", "8.0.8", "8.0.34", "8.0.9")
	if got := runtimeVersionAt(root); got != "8.0.34" {
		t.Fatalf("got %q want 8.0.34", got)
	}
}

func TestRuntimeVersionAtRejectsHollowTree(t *testing.T) {
	root := t.TempDir()
	// version dir without the framework dll (interrupted
	// extract) and no hostfxr: not a runtime.
	dir := filepath.Join(root, "shared",
		"Microsoft.WindowsDesktop.App", "8.0.34")
	if err := os.MkdirAll(dir, 0o755); err != nil {
		t.Fatal(err)
	}
	if got := runtimeVersionAt(root); got != "" {
		t.Fatalf("hollow tree counted: %q", got)
	}
}

func TestCandidateRootsOrder(t *testing.T) {
	env := map[string]string{
		"DOTNET_ROOT":  `D:\custom`,
		"ProgramFiles": `C:\Program Files`,
		"LOCALAPPDATA": `C:\Users\oz\AppData\Local`,
		"USERPROFILE":  `C:\Users\oz`,
	}
	roots := candidateRoots(`C:\deck`, func(k string) string {
		return env[k]
	})
	if len(roots) != 5 {
		t.Fatalf("want 5 candidates, got %v", roots)
	}
	if roots[0].Source != sourceEnv ||
		roots[1].Source != sourceLocal ||
		!strings.HasSuffix(roots[1].Root, localRuntimeDirName) {
		t.Fatalf("order wrong: %v", roots)
	}
}

func TestChildEnv(t *testing.T) {
	env := []string{"PATH=x", "DOTNET_ROOT=old"}
	// system runtime: env untouched (no pinning)
	got := childEnv(env, `C:\Program Files\dotnet`, "system 8.0.34")
	if len(got) != 2 || got[1] != "DOTNET_ROOT=old" {
		t.Fatalf("system env changed: %v", got)
	}
	// local install: DOTNET_ROOT replaced, not duplicated
	got = childEnv(env, `C:\deck\dotnet`, "local install 8.0.34")
	joined := strings.Join(got, ";")
	if strings.Count(joined, "DOTNET_ROOT=") != 1 ||
		!strings.Contains(joined, `DOTNET_ROOT=C:\deck\dotnet`) {
		t.Fatalf("local env wrong: %v", got)
	}
}

func TestExtractZipSlipGuard(t *testing.T) {
	dst := t.TempDir()
	zipPath := filepath.Join(dst, "evil.zip")
	f, err := os.Create(zipPath)
	if err != nil {
		t.Fatal(err)
	}
	w := zip.NewWriter(f)
	entry, _ := w.Create("../escape.txt")
	entry.Write([]byte("x"))
	w.Close()
	f.Close()
	if err := extractZip(zipPath,
		filepath.Join(dst, "out")); err == nil {
		t.Fatal("zip-slip entry extracted without error")
	}
	if _, err := os.Stat(filepath.Join(dst,
		"escape.txt")); err == nil {
		t.Fatal("escape.txt landed outside dst")
	}
}

func TestUsableVersion(t *testing.T) {
	for v, want := range map[string]bool{
		"8.0.34": true, "8.1.0": true,
		"9.0.0": false, "7.0.20": false,
		"": false, "8": false, "x.y": false,
	} {
		if got := usableVersion(v); got != want {
			t.Errorf("usableVersion(%q)=%v want %v", v, got, want)
		}
	}
}

//go:build !windows

package authclient

// non-windows (tests/dev): file is 0600 in a 0700 dir.
// windows build uses dpapi; that is the shipping surface.
func protect(plain []byte) ([]byte, error)    { return plain, nil }
func unprotect(sealed []byte) ([]byte, error) { return sealed, nil }

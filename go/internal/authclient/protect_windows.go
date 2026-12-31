//go:build windows

package authclient

import (
	"unsafe"

	"golang.org/x/sys/windows"
)

// dpapi user-scope, same precedent as shell token.dpapi.
func blobBytes(b *windows.DataBlob) []byte {
	out := make([]byte, b.Size)
	copy(out, unsafe.Slice(b.Data, b.Size))
	windows.LocalFree(windows.Handle(unsafe.Pointer(b.Data)))
	return out
}
func protect(plain []byte) ([]byte, error) {
	var out windows.DataBlob
	err := windows.CryptProtectData(
		&windows.DataBlob{Size: uint32(len(plain)), Data: &plain[0]},
		nil, nil, 0, nil, 0, &out)
	if err != nil {
		return nil, err
	}
	return append([]byte("dpapi:"), blobBytes(&out)...), nil
}
func unprotect(sealed []byte) ([]byte, error) {
	if len(sealed) < 6 || string(sealed[:6]) != "dpapi:" {
		return sealed, nil
	}
	data := sealed[6:]
	var out windows.DataBlob
	err := windows.CryptUnprotectData(
		&windows.DataBlob{Size: uint32(len(data)), Data: &data[0]},
		nil, nil, 0, nil, 0, &out)
	if err != nil {
		return nil, err
	}
	return blobBytes(&out), nil
}

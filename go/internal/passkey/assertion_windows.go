//go:build windows

package passkey

import (
	"fmt"
	"syscall"
	"unsafe"
)

// native webauthn.dll assertion, struct layouts per webauthn.h
// v1 options (same layouts the wpf NativeWebAuthn uses).
// allowCredentials is passed through: enrollment asks for a
// resident key only as "preferred", so a non-discoverable
// credential is only offered when the ceremony names it.

type clientData struct {
	version       uint32
	cbClientData  uint32
	pbClientData  *byte
	pwszHashAlgID *uint16
}

type credentials struct {
	count         uint32
	ppCredentials **credential
}

type extensions struct {
	count       uint32
	pExtensions unsafe.Pointer
}

type getAssertionOptions struct {
	version              uint32
	timeoutMs            uint32
	credentialList       credentials
	extensions           extensions
	authenticatorAttach  uint32
	requireUserVerif     int32
	userVerifRequirement uint32
	flags                uint32
	pwszU2fAppID         *uint16
	pbU2fAppID           *byte
	hwnd                 uintptr
}

type credential struct {
	version            uint32
	cbID               uint32
	pbID               *byte
	pwszCredentialType *uint16
}

type assertion struct {
	version             uint32
	cbAuthenticatorData uint32
	pbAuthenticatorData *byte
	cbSignature         uint32
	pbSignature         *byte
	credential          credential
	cbUserID            uint32
	pbUserID            *byte
}

var (
	webauthnDLL      = syscall.NewLazyDLL("webauthn.dll")
	procGetAssertion = webauthnDLL.NewProc(
		"WebAuthNAuthenticatorGetAssertion")
	procFreeAssertion = webauthnDLL.NewProc(
		"WebAuthNFreeAssertion")
	procGetErrorName = webauthnDLL.NewProc(
		"WebAuthNGetErrorName")
	kernel32DLL       = syscall.NewLazyDLL("kernel32.dll")
	procConsoleWindow = kernel32DLL.NewProc("GetConsoleWindow")
)

func readBytes(p *byte, n uint32) []byte {
	if p == nil || n == 0 {
		return nil
	}
	return append([]byte(nil),
		unsafe.Slice(p, int(n))...)
}

func GetAssertion(rpID, clientDataJSON string,
	allow [][]byte) (Assertion, error) {
	cdBytes := []byte(clientDataJSON)
	hashAlg, _ := syscall.UTF16PtrFromString("SHA-256")
	cd := clientData{
		version:       1,
		cbClientData:  uint32(len(cdBytes)),
		pbClientData:  &cdBytes[0],
		pwszHashAlgID: hashAlg,
	}
	opts := getAssertionOptions{
		version:              1,
		timeoutMs:            120000,
		authenticatorAttach:  0, // any
		requireUserVerif:     1,
		userVerifRequirement: 1, // required
	}
	hwnd, _, _ := procConsoleWindow.Call()
	opts.hwnd = hwnd

	credType, _ := syscall.UTF16PtrFromString("public-key")
	creds := make([]credential, len(allow))
	credPtrs := make([]*credential, len(allow))
	for i, id := range allow {
		creds[i] = credential{
			version:            1,
			cbID:               uint32(len(id)),
			pbID:               &allow[i][0],
			pwszCredentialType: credType,
		}
		credPtrs[i] = &creds[i]
	}
	if len(credPtrs) > 0 {
		opts.credentialList = credentials{
			count:         uint32(len(credPtrs)),
			ppCredentials: &credPtrs[0],
		}
	}

	rpPtr, _ := syscall.UTF16PtrFromString(rpID)
	var assertionPtr *assertion
	hr, _, _ := procGetAssertion.Call(
		hwnd,
		uintptr(unsafe.Pointer(rpPtr)),
		uintptr(unsafe.Pointer(&cd)),
		uintptr(unsafe.Pointer(&opts)),
		uintptr(unsafe.Pointer(&assertionPtr)))
	if hr != 0 || assertionPtr == nil {
		return Assertion{}, fmt.Errorf(
			"passkey assertion failed (0x%08x) — is a "+
				"hello/passkey credential enrolled for %s "+
				"on this machine? passcode still works",
			hr, rpID)
	}
	defer procFreeAssertion.Call(
		uintptr(unsafe.Pointer(assertionPtr)))
	return Assertion{
		CredentialID: readBytes(
			assertionPtr.credential.pbID,
			assertionPtr.credential.cbID),
		AuthenticatorData: readBytes(
			assertionPtr.pbAuthenticatorData,
			assertionPtr.cbAuthenticatorData),
		Signature: readBytes(
			assertionPtr.pbSignature,
			assertionPtr.cbSignature),
	}, nil
}

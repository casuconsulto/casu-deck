//go:build !windows

package passkey

import "errors"

// GetAssertion needs webauthn.dll; off windows the passcode
// path remains the login.
func GetAssertion(rpID, clientData string,
	allow [][]byte) (Assertion, error) {
	return Assertion{}, errors.New(
		"passkey login needs windows (webauthn.dll); " +
			"use the passcode")
}

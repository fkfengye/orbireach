//go:build windows

package windowscng

import "testing"

func TestStatusSignerRejectsNonDisposableNamesWithoutOpening(t *testing.T) {
	for _, name := range []string{"", "OrbiReach.LocalIdentity.P256.v1", "OrbiReach.statusdiag.some-key", "OrbiReach.statusdiag.0000000000000000000000000000000G", "Other.statusdiag.00000000000000000000000000000000"} {
		if disposableName(name) {
			t.Fatal("non-disposable name accepted")
		}
		s, e := OpenDisposableStatusSigner(name)
		if e == nil || s != nil {
			t.Fatal("non-disposable key opened")
		}
	}
	if !disposableName("OrbiReach.statusdiag.0123456789abcdef0123456789abcdef") {
		t.Fatal("valid diagnostic naming denied")
	}
}

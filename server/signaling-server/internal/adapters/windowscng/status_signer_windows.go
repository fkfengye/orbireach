//go:build windows

// Package windowscng opens narrowly scoped existing application identities
// for authenticated status TLS. It never creates or exports a private key.
package windowscng

import (
	"crypto"
	"crypto/ecdsa"
	"crypto/elliptic"
	"encoding/asn1"
	"encoding/binary"
	"errors"
	"fmt"
	"io"
	"math/big"
	"strings"
	"sync"
	"syscall"
	"unsafe"
)

const silentFlag = 0x40

var dll = syscall.NewLazyDLL("ncrypt.dll")
var openProvider = dll.NewProc("NCryptOpenStorageProvider")
var openKey = dll.NewProc("NCryptOpenKey")
var getProperty = dll.NewProc("NCryptGetProperty")
var exportKey = dll.NewProc("NCryptExportKey")
var signHash = dll.NewProc("NCryptSignHash")
var freeObject = dll.NewProc("NCryptFreeObject")

func statusError(op string, status uintptr) error {
	if uint32(status) == 0 {
		return nil
	}
	return fmt.Errorf("%s: CNG status 0x%08x", op, uint32(status))
}
func free(handle uintptr) error {
	if handle == 0 {
		return nil
	}
	r, _, _ := freeObject.Call(handle)
	return statusError("free", r)
}
func disposableName(name string) bool {
	const prefix = "OrbiReach.statusdiag."
	if !strings.HasPrefix(name, prefix) || len(name) != len(prefix)+32 {
		return false
	}
	for _, c := range name[len(prefix):] {
		if !(c >= '0' && c <= '9' || c >= 'a' && c <= 'f') {
			return false
		}
	}
	return true
}
func dword(key uintptr, property string) (uint32, error) {
	p, e := syscall.UTF16PtrFromString(property)
	if e != nil {
		return 0, e
	}
	var value, n uint32
	r, _, _ := getProperty.Call(key, uintptr(unsafe.Pointer(p)), uintptr(unsafe.Pointer(&value)), 4, uintptr(unsafe.Pointer(&n)), 0)
	if e = statusError("property", r); e != nil {
		return 0, e
	}
	if n != 4 {
		return 0, errors.New("invalid CNG property size")
	}
	return value, nil
}

type Signer struct {
	mu            sync.Mutex
	key, provider uintptr
	public        *ecdsa.PublicKey
	used          bool
}

// OpenDisposableStatusSigner only opens existing randomly named diagnostic
// keys created by the explicit native UI. Real device identities and arbitrary
// named keys are excluded. No key enumeration or private export is performed.
func OpenDisposableStatusSigner(name string) (result *Signer, err error) {
	if !disposableName(name) {
		return nil, errors.New("not a disposable status key")
	}
	return openStatusSigner(name)
}

// OpenLocalIdentityStatusSigner is used only by the explicit authenticated
// login flow, after TLS server authentication. No caller-chosen key name.
func OpenLocalIdentityStatusSigner() (*Signer, error) {
	return openStatusSigner("OrbiReach.LocalIdentity.P256.v1")
}

func openStatusSigner(name string) (result *Signer, err error) {
	providerName, _ := syscall.UTF16PtrFromString("Microsoft Software Key Storage Provider")
	keyName, _ := syscall.UTF16PtrFromString(name)
	var provider, key uintptr
	r, _, _ := openProvider.Call(uintptr(unsafe.Pointer(&provider)), uintptr(unsafe.Pointer(providerName)), 0)
	if e := statusError("provider", r); e != nil {
		return nil, e
	}
	defer func() {
		if result == nil {
			err = errors.Join(err, free(key), free(provider))
		}
	}()
	r, _, _ = openKey.Call(provider, uintptr(unsafe.Pointer(&key)), uintptr(unsafe.Pointer(keyName)), 0, silentFlag)
	if e := statusError("open existing key", r); e != nil {
		return nil, e
	}
	for _, p := range []struct {
		name     string
		expected uint32
	}{{"Export Policy", 0}, {"Key Usage", 2}, {"Length", 256}, {"Key Type", 0}} {
		got, e := dword(key, p.name)
		if e != nil || got != p.expected {
			return nil, fmt.Errorf("incompatible CNG key policy: %s", p.name)
		}
	}
	blobType, _ := syscall.UTF16PtrFromString("ECCPUBLICBLOB")
	var blob [72]byte
	var size uint32
	r, _, _ = exportKey.Call(key, 0, uintptr(unsafe.Pointer(blobType)), 0,
		uintptr(unsafe.Pointer(&blob[0])), uintptr(len(blob)), uintptr(unsafe.Pointer(&size)), silentFlag)
	if e := statusError("public key export", r); e != nil {
		return nil, e
	}
	if size != 72 || binary.LittleEndian.Uint32(blob[:4]) != 0x31534345 || binary.LittleEndian.Uint32(blob[4:8]) != 32 {
		return nil, errors.New("invalid P-256 public blob")
	}
	x, y := new(big.Int).SetBytes(blob[8:40]), new(big.Int).SetBytes(blob[40:72])
	if !elliptic.P256().IsOnCurve(x, y) {
		return nil, errors.New("invalid public point")
	}
	return &Signer{key: key, provider: provider, public: &ecdsa.PublicKey{Curve: elliptic.P256(), X: x, Y: y}}, nil
}
func (s *Signer) Public() crypto.PublicKey {
	if s == nil || s.public == nil {
		return nil
	}
	return &ecdsa.PublicKey{Curve: elliptic.P256(), X: new(big.Int).Set(s.public.X), Y: new(big.Int).Set(s.public.Y)}
}
func (s *Signer) Sign(_ io.Reader, digest []byte, opts crypto.SignerOpts) ([]byte, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	if s.key == 0 || s.used || opts == nil || opts.HashFunc() != crypto.SHA256 || len(digest) != 32 {
		return nil, errors.New("invalid one-shot TLS signing request")
	}
	s.used = true
	var raw [64]byte
	var size uint32
	r, _, _ := signHash.Call(s.key, 0, uintptr(unsafe.Pointer(&digest[0])), uintptr(len(digest)),
		uintptr(unsafe.Pointer(&raw[0])), uintptr(len(raw)), uintptr(unsafe.Pointer(&size)), silentFlag)
	if e := statusError("sign", r); e != nil {
		return nil, e
	}
	if size != 64 {
		return nil, errors.New("invalid CNG signature size")
	}
	signature := struct{ R, S *big.Int }{new(big.Int).SetBytes(raw[:32]), new(big.Int).SetBytes(raw[32:])}
	out, e := asn1.Marshal(signature)
	if e != nil {
		return nil, e
	}
	if !ecdsa.VerifyASN1(s.public, digest, out) {
		return nil, errors.New("CNG signature failed public verification")
	}
	return out, nil
}
func (s *Signer) Close() error {
	if s == nil {
		return nil
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	e := errors.Join(free(s.key), free(s.provider))
	s.key = 0
	s.provider = 0
	return e
}

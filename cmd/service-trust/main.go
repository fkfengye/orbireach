// The Windows client runs this credential-free helper for an explicitly
// configured private signaling service. No listener or application protocol.
package main

import (
	"bytes"
	"context"
	"encoding/json"
	"fmt"
	"io"
	"os"
	"universalremote/internal/adapters/identitytls"
	"universalremote/internal/domain"
)

func decodeStrict(in io.Reader, target any, allowed map[string]bool) error {
	return decodeStrictLimit(in, target, allowed, 32768)
}
func decodeStrictLimit(in io.Reader, target any, allowed map[string]bool, limit int) error {
	raw, e := io.ReadAll(io.LimitReader(in, int64(limit)+1))
	if e != nil || len(raw) == 0 || len(raw) > limit {
		return domain.ErrInvalid
	}
	dec := json.NewDecoder(bytes.NewReader(raw))
	dec.DisallowUnknownFields()
	if e = dec.Decode(target); e != nil {
		return e
	}
	if e = dec.Decode(new(any)); e != io.EOF {
		return domain.ErrInvalid
	}
	walk := json.NewDecoder(bytes.NewReader(raw))
	token, e := walk.Token()
	if e != nil || token != json.Delim('{') {
		return domain.ErrInvalid
	}
	for walk.More() {
		key, e := walk.Token()
		if e != nil {
			return e
		}
		name, ok := key.(string)
		if !ok || !allowed[name] {
			return domain.ErrInvalid
		}
		delete(allowed, name)
		var value json.RawMessage
		if e = walk.Decode(&value); e != nil {
			return e
		}
	}
	if len(allowed) != 0 {
		return domain.ErrInvalid
	}
	if _, e = walk.Token(); e != nil {
		return e
	}
	return nil
}
func decodeProfile(in io.Reader) (identitytls.ServiceTrustProfile, error) {
	var p identitytls.ServiceTrustProfile
	raw, e := io.ReadAll(io.LimitReader(in, 16385))
	if e != nil || len(raw) > 16384 {
		return p, domain.ErrInvalid
	}
	e = decodeStrict(bytes.NewReader(raw), &p, map[string]bool{"route": true, "port": true, "serviceName": true, "rootDER": true})
	return p, e
}

func run(in io.Reader, out io.Writer) error {
	p, e := decodeProfile(in)
	if e != nil {
		return e
	}
	return json.NewEncoder(out).Encode(identitytls.VerifyServiceTrust(context.Background(), p))
}
func main() {
	if len(os.Args) == 2 && (os.Args[1] == "--authenticated-directory-login" || os.Args[1] == "--authenticated-directory-login-test") {
		if e := runDirectoryLogin(os.Stdin, os.Stdout, os.Args[1] == "--authenticated-directory-login-test"); e != nil {
			fmt.Fprintln(os.Stderr, "authenticated directory login ended")
			os.Exit(2)
		}
		return
	}
	if len(os.Args) == 2 && (os.Args[1] == "--authenticated-status-login" || os.Args[1] == "--authenticated-status-login-test") {
		if e := runStatusLogin(os.Stdin, os.Stdout, os.Args[1] == "--authenticated-status-login-test"); e != nil {
			fmt.Fprintln(os.Stderr, "authenticated status login ended")
			os.Exit(2)
		}
		return
	}
	if len(os.Args) == 2 && os.Args[1] == "--authenticated-status-diagnostic" {
		if e := runAuthenticatedDiagnostic(os.Stdin, os.Stdout); e != nil {
			fmt.Fprintln(os.Stderr, "authenticated status diagnostic failed")
			os.Exit(2)
		}
		return
	}
	if len(os.Args) != 1 {
		fmt.Fprintln(os.Stderr, "expected an explicit service profile on stdin")
		os.Exit(2)
	}
	if e := run(os.Stdin, os.Stdout); e != nil {
		fmt.Fprintln(os.Stderr, "invalid service trust profile")
		os.Exit(2)
	}
}

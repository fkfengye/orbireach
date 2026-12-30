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

func decodeProfile(in io.Reader) (identitytls.ServiceTrustProfile, error) {
	var p identitytls.ServiceTrustProfile
	raw, e := io.ReadAll(io.LimitReader(in, 16385))
	if e != nil || len(raw) == 0 || len(raw) > 16384 {
		return p, domain.ErrInvalid
	}
	dec := json.NewDecoder(bytes.NewReader(raw))
	dec.DisallowUnknownFields()
	if e = dec.Decode(&p); e != nil {
		return p, e
	}
	if e = dec.Decode(new(any)); e != io.EOF {
		return p, domain.ErrInvalid
	}
	walk := json.NewDecoder(bytes.NewReader(raw))
	token, e := walk.Token()
	if e != nil || token != json.Delim('{') {
		return p, domain.ErrInvalid
	}
	allowed := map[string]bool{"route": true, "port": true, "serviceName": true, "rootDER": true}
	for walk.More() {
		key, e := walk.Token()
		if e != nil {
			return p, e
		}
		name, ok := key.(string)
		if !ok || !allowed[name] {
			return p, domain.ErrInvalid
		}
		delete(allowed, name)
		var value json.RawMessage
		if e = walk.Decode(&value); e != nil {
			return p, e
		}
	}
	if len(allowed) != 0 {
		return p, domain.ErrInvalid
	}
	if _, e = walk.Token(); e != nil {
		return p, e
	}
	return p, nil
}

func run(in io.Reader, out io.Writer) error {
	p, e := decodeProfile(in)
	if e != nil {
		return e
	}
	return json.NewEncoder(out).Encode(identitytls.VerifyServiceTrust(context.Background(), p))
}
func main() {
	if len(os.Args) != 1 {
		fmt.Fprintln(os.Stderr, "expected an explicit service profile on stdin")
		os.Exit(2)
	}
	if e := run(os.Stdin, os.Stdout); e != nil {
		fmt.Fprintln(os.Stderr, "invalid service trust profile")
		os.Exit(2)
	}
}

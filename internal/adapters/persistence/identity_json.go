package persistence

import (
	"bytes"
	"encoding/json"
	"fmt"
	"io"
	"unicode/utf8"
	"universalremote/internal/domain"
)

// Strict shape validation avoids encoding/json's duplicate/alias field
// behavior. Missing/null lists or explicit null revocation are not treated as
// empty/active. Only the two documented catalog schemas are accepted.
func decodeIdentityCatalog(raw []byte) (domain.IdentitySnapshot, error) {
	var s domain.IdentitySnapshot
	if !utf8.Valid(raw) {
		return s, fmt.Errorf("catalog is not valid UTF-8")
	}
	dec := json.NewDecoder(bytes.NewReader(raw))
	dec.UseNumber()
	if err := scanJSONValue(dec, 0); err != nil {
		return s, fmt.Errorf("invalid catalog JSON: %w", err)
	}
	if _, err := dec.Token(); err != io.EOF {
		return s, fmt.Errorf("trailing identity catalog data")
	}
	obj, err := exactObject(raw, []string{"version", "identities", "relationships"}, nil)
	if err != nil {
		return s, err
	}
	var version int
	if err = json.Unmarshal(obj["version"], &version); err != nil {
		return s, err
	}
	if version != domain.LegacyIdentityCatalogVersion && version != domain.IdentityCatalogVersion {
		return s, fmt.Errorf("unsupported identity catalog version: %d", version)
	}
	var ids, rels []json.RawMessage
	if err = json.Unmarshal(obj["identities"], &ids); err != nil || ids == nil {
		return s, fmt.Errorf("invalid identities array")
	}
	if err = json.Unmarshal(obj["relationships"], &rels); err != nil || rels == nil {
		return s, fmt.Errorf("invalid relationships array")
	}
	if len(ids) > domain.MaxIdentities || len(rels) > domain.MaxRelationships {
		return s, domain.ErrLimit
	}
	required := []string{"id", "publicKey", "name", "createdAt"}
	if version == domain.IdentityCatalogVersion {
		required = append(required, "algorithm")
	}
	for _, item := range ids {
		if _, err = exactObject(item, required, nil); err != nil {
			return s, err
		}
	}
	for _, item := range rels {
		v, e := exactObject(item, []string{"a", "b", "approvedAt"}, []string{"revokedAt"})
		if e != nil {
			return s, e
		}
		if ts, ok := v["revokedAt"]; ok && bytes.Equal(bytes.TrimSpace(ts), []byte("null")) {
			return s, fmt.Errorf("null revokedAt is ambiguous")
		}
	}
	dec = json.NewDecoder(bytes.NewReader(raw))
	dec.DisallowUnknownFields()
	if err = dec.Decode(&s); err != nil {
		return domain.IdentitySnapshot{}, err
	}
	if err = s.Validate(); err != nil {
		return domain.IdentitySnapshot{}, err
	}
	return s, nil
}

func exactObject(raw []byte, required, optional []string) (map[string]json.RawMessage, error) {
	var obj map[string]json.RawMessage
	if err := json.Unmarshal(raw, &obj); err != nil || obj == nil {
		return nil, fmt.Errorf("expected catalog object")
	}
	allowed := make(map[string]bool, len(required)+len(optional))
	for _, key := range required {
		if _, ok := obj[key]; !ok {
			return nil, fmt.Errorf("missing catalog field %q", key)
		}
		allowed[key] = true
	}
	for _, key := range optional {
		allowed[key] = true
	}
	for key := range obj {
		if !allowed[key] {
			return nil, fmt.Errorf("unexpected catalog field %q", key)
		}
	}
	return obj, nil
}

func scanJSONValue(dec *json.Decoder, depth int) error {
	if depth > 8 {
		return fmt.Errorf("catalog nesting exceeds limit")
	}
	v, err := dec.Token()
	if err != nil {
		return err
	}
	delim, ok := v.(json.Delim)
	if !ok {
		return nil
	}
	switch delim {
	case '{':
		seen := map[string]bool{}
		for dec.More() {
			raw, e := dec.Token()
			if e != nil {
				return e
			}
			key, ok := raw.(string)
			if !ok || seen[key] {
				return fmt.Errorf("duplicate or invalid object key")
			}
			seen[key] = true
			if e = scanJSONValue(dec, depth+1); e != nil {
				return e
			}
		}
		end, e := dec.Token()
		if e != nil {
			return e
		}
		if end != json.Delim('}') {
			return fmt.Errorf("invalid object end")
		}
	case '[':
		for dec.More() {
			if e := scanJSONValue(dec, depth+1); e != nil {
				return e
			}
		}
		end, e := dec.Token()
		if e != nil {
			return e
		}
		if end != json.Delim(']') {
			return fmt.Errorf("invalid array end")
		}
	default:
		return fmt.Errorf("invalid JSON delimiter")
	}
	return nil
}

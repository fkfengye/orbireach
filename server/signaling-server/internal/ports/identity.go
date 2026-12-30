// Package ports defines application dependencies; implementations belong to adapters.
package ports

import (
	"time"
	"universalremote/internal/domain"
)

type Clock func() time.Time

// IdentityStore holds public enrollment and mutual trust metadata only. Do
// not store client private keys, bearer tokens, session grants or media.
type IdentityStore interface {
	Load() (domain.IdentitySnapshot, error)
	Save(domain.IdentitySnapshot) error
}

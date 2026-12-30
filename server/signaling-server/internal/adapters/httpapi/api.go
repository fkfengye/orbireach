package httpapi

import (
	"encoding/json"
	"errors"
	"io"
	"net/http"
	"strings"
	"sync"
	"time"
	"universalremote/internal/application"
	"universalremote/internal/domain"
)

// HubService is the HTTP adapter's application boundary.
type HubService interface {
	Register(string, string, bool) (application.Credentials, error)
	Poll(string) (application.Poll, error)
	Request(string, string) (domain.Session, error)
	Decide(string, string, bool) (domain.Session, error)
	Signal(string, string, string, string) error
	End(string, string) error
	Logout(string) error
}

type API struct {
	Service  HubService
	ICE      []map[string]any
	mu       sync.Mutex
	attempts map[string]attempt
}
type attempt struct {
	count int
	until time.Time
}

func New(service HubService, ice []map[string]any) *API {
	return &API{Service: service, ICE: ice, attempts: map[string]attempt{}}
}
func reply(w http.ResponseWriter, status int, data any) {
	w.Header().Set("Content-Type", "application/json")
	w.Header().Set("Cache-Control", "no-store")
	w.WriteHeader(status)
	_ = json.NewEncoder(w).Encode(data)
}
func errReply(w http.ResponseWriter, e error) {
	code := 500
	switch {
	case errors.Is(e, application.ErrUnauthorized):
		code = 401
	case errors.Is(e, application.ErrNotFound):
		code = 404
	case errors.Is(e, application.ErrInvalid):
		code = 400
	case errors.Is(e, application.ErrConflict):
		code = 409
	case errors.Is(e, application.ErrLimit):
		code = 429
	}
	message := "internal error"
	if code != 500 {
		message = e.Error()
	}
	reply(w, code, map[string]string{"error": message})
}
func decode(w http.ResponseWriter, r *http.Request, data any) bool {
	if !strings.HasPrefix(r.Header.Get("Content-Type"), "application/json") {
		reply(w, 415, map[string]string{"error": "JSON required"})
		return false
	}
	r.Body = http.MaxBytesReader(w, r.Body, 65000)
	dec := json.NewDecoder(r.Body)
	dec.DisallowUnknownFields()
	if dec.Decode(data) != nil || dec.Decode(&struct{}{}) != io.EOF {
		reply(w, 400, map[string]string{"error": "invalid JSON"})
		return false
	}
	return true
}
func token(r *http.Request) string {
	h := r.Header.Get("Authorization")
	if !strings.HasPrefix(h, "Bearer ") {
		return ""
	}
	return strings.TrimPrefix(h, "Bearer ")
}
func (a *API) allowed() bool {
	a.mu.Lock()
	defer a.mu.Unlock()
	n := time.Now()
	v := a.attempts["all"]
	if n.After(v.until) {
		v = attempt{until: n.Add(time.Minute)}
	}
	if v.count >= 30 {
		return false
	}
	v.count++
	a.attempts["all"] = v
	return true
}
func (a *API) Routes(m *http.ServeMux) {
	m.HandleFunc("POST /api/register", func(w http.ResponseWriter, r *http.Request) {
		if !a.allowed() {
			errReply(w, application.ErrLimit)
			return
		}
		var b struct {
			Secret   string `json:"secret"`
			Name     string `json:"name"`
			CanShare bool   `json:"canShare"`
		}
		if !decode(w, r, &b) {
			return
		}
		result, e := a.Service.Register(b.Secret, b.Name, b.CanShare)
		if e != nil {
			errReply(w, e)
			return
		}
		reply(w, 201, result)
	})
	m.HandleFunc("GET /api/poll", func(w http.ResponseWriter, r *http.Request) {
		p, e := a.Service.Poll(token(r))
		if e != nil {
			errReply(w, e)
			return
		}
		reply(w, 200, p)
	})
	m.HandleFunc("GET /api/config", func(w http.ResponseWriter, r *http.Request) {
		// Config excludes account secrets; TURN remains intentionally disabled in prototype.
		reply(w, 200, map[string]any{"iceServers": a.ICE, "version": "0.1", "scope": "view"})
	})
	m.HandleFunc("POST /api/request", func(w http.ResponseWriter, r *http.Request) {
		var b struct {
			Target string `json:"target"`
		}
		if !decode(w, r, &b) {
			return
		}
		s, e := a.Service.Request(token(r), b.Target)
		if e != nil {
			errReply(w, e)
			return
		}
		reply(w, 201, s)
	})
	m.HandleFunc("POST /api/decide", func(w http.ResponseWriter, r *http.Request) {
		var b struct {
			ID     string `json:"id"`
			Accept bool   `json:"accept"`
		}
		if !decode(w, r, &b) {
			return
		}
		s, e := a.Service.Decide(token(r), b.ID, b.Accept)
		if e != nil {
			errReply(w, e)
			return
		}
		reply(w, 200, s)
	})
	m.HandleFunc("POST /api/signal", func(w http.ResponseWriter, r *http.Request) {
		var b struct {
			ID   string `json:"id"`
			Kind string `json:"kind"`
			SDP  string `json:"sdp"`
		}
		if !decode(w, r, &b) {
			return
		}
		if e := a.Service.Signal(token(r), b.ID, b.Kind, b.SDP); e != nil {
			errReply(w, e)
			return
		}
		reply(w, 200, map[string]bool{"ok": true})
	})
	m.HandleFunc("POST /api/end", func(w http.ResponseWriter, r *http.Request) {
		var b struct {
			ID string `json:"id"`
		}
		if !decode(w, r, &b) {
			return
		}
		if e := a.Service.End(token(r), b.ID); e != nil {
			errReply(w, e)
			return
		}
		reply(w, 200, map[string]bool{"ok": true})
	})
	m.HandleFunc("POST /api/logout", func(w http.ResponseWriter, r *http.Request) {
		if e := a.Service.Logout(token(r)); e != nil {
			errReply(w, e)
			return
		}
		reply(w, 200, map[string]bool{"ok": true})
	})
}

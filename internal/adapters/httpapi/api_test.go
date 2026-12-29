package httpapi

import (
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
	"universalremote/internal/application"
)

func TestHTTPBoundary(t *testing.T) {
	s := application.New("0123456789abcdef0123456789abcdef", nil)
	mux := http.NewServeMux()
	New(s, nil).Routes(mux)
	for _, tt := range []struct {
		method, path, body, ct string
		status                 int
	}{
		{"GET", "/api/poll", "", "", 401},
		{"POST", "/api/register", `{"secret":"oops","name":"pc","canShare":true}`, "application/json", 401},
		{"POST", "/api/register", `{"secret":"0123456789abcdef0123456789abcdef","name":"pc","canShare":true,"unsafe":true}`, "application/json", 400},
		{"POST", "/api/register", `{"secret":"0123456789abcdef0123456789abcdef","name":"pc","canShare":true}`, "text/plain", 415},
		{"POST", "/api/register", `{"secret":"0123456789abcdef0123456789abcdef","name":"pc","canShare":true}`, "application/json", 201},
		{"POST", "/api/signal", `{"id":"fake","kind":"offer","sdp":"v=0"}`, "application/json", 401},
	} {
		r := httptest.NewRequest(tt.method, tt.path, strings.NewReader(tt.body))
		r.Header.Set("Content-Type", tt.ct)
		w := httptest.NewRecorder()
		mux.ServeHTTP(w, r)
		if w.Code != tt.status {
			t.Fatalf("%s %s: got %d want %d body=%s", tt.method, tt.path, w.Code, tt.status, w.Body)
		}
	}
}

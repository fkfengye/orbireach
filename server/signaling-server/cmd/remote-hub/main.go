package main

import (
	"context"
	"crypto/tls"
	"flag"
	"fmt"
	"log"
	"net"
	"net/http"
	"os"
	"os/signal"
	"strings"
	"time"
	"universalremote/internal/adapters/httpapi"
	"universalremote/internal/application"
	"universalremote/web"
)

var desktopMode bool

func fail(err error) {
	if desktopMode {
		desktopNotice("Remote Hub - startup error", err.Error(), true)
	}
	log.Fatal(err)
}

func main() {
	desktop := flag.Bool("desktop", len(os.Args) == 1, "show launch status and open the local browser")

	addr := flag.String("listen", "127.0.0.1:8787", "local address; non-loopback requires TLS certificate and key")
	cert := flag.String("cert", "", "TLS certificate file (trusted by clients)")
	key := flag.String("key", "", "TLS key file")
	stun := flag.String("stun", "", "optional operator-approved STUN URL; no third-party default")
	identityConfig := flag.String("identity-config", "", "explicit identity deployment JSON (loopback status and pairing only)")
	identityAction := flag.String("identity-action", "", "check, init, admit, revoke, profile, issue or serve")
	identityCert := flag.String("identity-cert", "", "public client certificate DER for offline admission")
	identityDigest := flag.String("identity-digest", "", "independently verified full certificate SHA-256")
	identityFingerprint := flag.String("identity-fingerprint", "", "independently verified full device public-key SHA-256")
	var issue offlineIssueRequest
	flag.StringVar(&issue.CSRPath, "identity-csr", "", "public device PKCS#10 DER request for offline issuance")
	flag.StringVar(&issue.RequestDigest, "identity-request-digest", "", "verified full public request SHA-256")
	flag.StringVar(&issue.IssuerKeyPath, "identity-issuer-key", "", "explicit protected offline P-256 signer outside deployment")
	flag.StringVar(&issue.OutputPath, "identity-output", "", "new public DER output path; never overwritten")
	flag.Parse()
	identitySelected, previewSelected, issueSelected := false, false, false
	flag.Visit(func(f *flag.Flag) {
		if strings.HasPrefix(f.Name, "identity-") {
			identitySelected = true
			switch f.Name {
			case "identity-csr", "identity-request-digest", "identity-issuer-key", "identity-output":
				issueSelected = true
			}
		} else {
			previewSelected = true
		}
	})
	if identitySelected {
		if previewSelected || flag.NArg() != 0 || *identityConfig == "" {
			fail(fmt.Errorf("identity deployment must be explicitly selected without preview flags"))
		}
		ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt)
		defer stop()
		if *identityAction == "issue" {
			if *identityCert != "" || *identityDigest != "" {
				fail(fmt.Errorf("identity issue requires distinct public request digest and no admission certificate flags"))
			}
			issue.Fingerprint = *identityFingerprint
			if e := runOfflineIdentityIssue(*identityConfig, issue, os.Stdout); e != nil {
				fail(e)
			}
			return
		}
		if issueSelected {
			fail(fmt.Errorf("offline issuance flags are forbidden outside issue mode"))
		}
		if e := runIdentityDeployment(ctx, *identityConfig, *identityAction, *identityCert, *identityDigest, *identityFingerprint, os.Stdout); e != nil {
			fail(e)
		}
		return
	}
	desktopMode = *desktop
	host, _, e := net.SplitHostPort(*addr)
	if e != nil {
		fail(e)
	}
	ip := net.ParseIP(host)
	local := host == "localhost" || ip != nil && ip.IsLoopback()
	if !local && (*cert == "" || *key == "") {
		fail(fmt.Errorf("non-loopback binding requires TLS; refusing insecure remote login"))
	}
	if (*cert == "") != (*key == "") {
		fail(fmt.Errorf("certificate and key must be provided together"))
	}
	owner := os.Getenv("REMOTE_OWNER_SECRET")
	if owner == "" {
		owner, e = application.RandomID(16)
		if e != nil {
			fail(e)
		}
		fmt.Println("Temporary owner enrollment key (keep private):", owner)
	} else if len(owner) < 32 {
		fail(fmt.Errorf("REMOTE_OWNER_SECRET must be at least 32 characters"))
	}
	ice := []map[string]any{}
	if *stun != "" {
		if !strings.HasPrefix(*stun, "stun:") && !strings.HasPrefix(*stun, "stuns:") {
			fail(fmt.Errorf("expected STUN URL"))
		}
		ice = append(ice, map[string]any{"urls": []string{*stun}})
	}
	svc := application.New(owner, nil)
	mux := http.NewServeMux()
	httpapi.New(svc, ice).Routes(mux)
	mux.Handle("GET /", http.FileServer(http.FS(web.Files)))
	handler := http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("X-Content-Type-Options", "nosniff")
		w.Header().Set("Referrer-Policy", "no-referrer")
		w.Header().Set("X-Frame-Options", "DENY")
		w.Header().Set("Cross-Origin-Resource-Policy", "same-origin")
		w.Header().Set("Content-Security-Policy", "default-src 'self'; script-src 'self'; style-src 'self'; "+
			"media-src 'self' blob:; connect-src 'self'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'")
		if r.Method == "POST" && (r.Header.Get("Sec-Fetch-Site") == "cross-site" || r.Header.Get("Sec-Fetch-Site") == "same-site") {
			http.Error(w, "cross-origin denied", 403)
			return
		}
		mux.ServeHTTP(w, r)
	})
	srv := &http.Server{
		Addr: *addr, Handler: handler, ReadHeaderTimeout: 5 * time.Second, ReadTimeout: 15 * time.Second,
		WriteTimeout: 15 * time.Second, IdleTimeout: 30 * time.Second, MaxHeaderBytes: 16384,
		TLSConfig: &tls.Config{MinVersion: tls.VersionTLS12},
	}
	ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt)
	defer stop()
	go func() {
		t := time.NewTicker(5 * time.Second)
		defer t.Stop()
		for {
			select {
			case <-t.C:
				svc.Sweep()
			case <-ctx.Done():
				return
			}
		}
	}()
	go func() {
		<-ctx.Done()
		c, cancel := context.WithTimeout(context.Background(), 5*time.Second)
		defer cancel()
		srv.Shutdown(c)
	}()
	listener, err := net.Listen("tcp", *addr)
	if err != nil {
		fail(fmt.Errorf("Cannot listen on %s: %w. If another Remote Hub is already running, use that window or close it first.", *addr, err))
	}
	defer listener.Close()
	scheme := "http"
	if *cert != "" {
		scheme = "https"
	}
	url := scheme + "://" + listener.Addr().String() + "/"
	fmt.Println("Remote Hub 0.1.1 | " + url)
	fmt.Println("Keep this window open; press Ctrl+C to stop the local service.")
	if desktopMode && local {
		go func() {
			// Wait for the listener to serve the expected local app before opening.
			client := &http.Client{Timeout: time.Second, Transport: &http.Transport{Proxy: nil}}
			for i := 0; i < 20; i++ {
				resp, err := client.Get(url + "api/config")
				if err == nil {
					resp.Body.Close()
					if resp.StatusCode == 200 {
						if err := openLocalBrowser(url); err != nil {
							fmt.Println("Browser launch failed:", err)
						}
						desktopNotice("Remote Hub 0.1.1", "本机服务已启动。\n\n界面："+url+"\n\n本次登记密钥："+owner+"\n\n请妥善保管。按 Ctrl+C 复制本窗口文本。关闭控制台可结束服务。", false)
						return
					}
				}
				time.Sleep(150 * time.Millisecond)
			}
			desktopNotice("Remote Hub - startup status", "服务未通过本地就绪检查。请检查控制台输出。", true)
		}()
	}
	if *cert != "" {
		e = srv.ServeTLS(listener, *cert, *key)
	} else {
		e = srv.Serve(listener)
	}
	if e != nil && e != http.ErrServerClosed {
		fail(e)
	}
}

// SPDX-License-Identifier: GPL-3.0-or-later
package main

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"net/http/cookiejar"
	"net/url"
	"strings"
	"testing"

	"github.com/go-musicfox/netease-music/util"
)

type playlistRoundTrip func(*http.Request) (*http.Response, error)

func (f playlistRoundTrip) RoundTrip(r *http.Request) (*http.Response, error) { return f(r) }

func TestPlaylistWEAPITransport(t *testing.T) {
	previousJar := util.GetGlobalCookieJar()
	previousTransport := http.DefaultTransport
	t.Cleanup(func() { util.SetGlobalCookieJar(previousJar); http.DefaultTransport = previousTransport })
	jar, err := cookiejar.New(nil)
	if err != nil {
		t.Fatal(err)
	}
	target, _ := url.Parse(playlistDetailURL)
	jar.SetCookies(target, []*http.Cookie{{Name: "__csrf", Value: "fixture", Path: "/"}})
	util.SetGlobalCookieJar(jar)

	for _, fixture := range []struct {
		name string
		http int
		body string
		want string
	}{
		{"success", 200, `{"code":200,"playlist":{"id":42,"trackCount":0,"tracks":[]}}`, ""},
		{"old gateway", 502, "<html>Bad Gateway</html>", "code: 502"},
		{"html with success status", 200, "<html>Bad Gateway</html>", "RESPONSE"},
		{"missing api code", 200, `{"playlist":{}}`, "RESPONSE"},
		{"api rejection", 200, `{"code":403}`, "code: 403"},
	} {
		t.Run(fixture.name, func(t *testing.T) {
			http.DefaultTransport = playlistRoundTrip(func(r *http.Request) (*http.Response, error) {
				if r.Method != http.MethodPost || r.URL.String() != playlistDetailURL {
					t.Fatalf("unexpected request: %s %s", r.Method, r.URL)
				}
				cookie, err := r.Cookie("__csrf")
				if err != nil || cookie.Value != "fixture" {
					t.Fatal("request did not use the existing cookie jar")
				}
				if err := r.ParseForm(); err != nil || r.Form.Get("params") == "" || r.Form.Get("encSecKey") == "" || r.Form.Has("eparams") {
					t.Fatal("request did not use a WEAPI form")
				}
				return &http.Response{StatusCode: fixture.http, Header: make(http.Header), Body: io.NopCloser(strings.NewReader(fixture.body))}, nil
			})
			params := map[string]interface{}{"id": "42"}
			_, err := requestPlaylist(context.Background(), playlistDetailURL, params)
			if params["csrf_token"] != "fixture" {
				t.Fatal("WEAPI payload did not use the existing CSRF cookie")
			}
			if fixture.want == "" && err != nil || fixture.want != "" && (err == nil || !strings.Contains(err.Error(), fixture.want)) {
				t.Fatalf("unexpected failure: %v", err)
			}
		})
	}
}

func TestReadPlaylistEmptyAndMalformed(t *testing.T) {
	for _, fixture := range []struct {
		body string
		ok   bool
	}{
		{`{"playlist":{"id":42,"trackCount":0,"tracks":[]}}`, true},
		{`{"playlist":{"id":42,"trackCount":0,"tracks":null}}`, false},
		{`{"playlist":{"id":42,"tracks":[]}}`, false},
		{`{"playlist":{"id":42,"trackCount":3,"tracks":[]}}`, false},
		{`{"playlist":{"id":99,"trackCount":0,"tracks":[]}}`, false},
		{`{"playlist":{}}`, false},
		{"<html>Bad Gateway</html>", false},
	} {
		for _, all := range []bool{false, true} {
			_, tracks, err := readPlaylist(42, all, func(string, map[string]interface{}) ([]byte, error) {
				return []byte(fixture.body), nil
			})
			if fixture.ok {
				body, _ := json.Marshal(tracks)
				if err != nil || string(body) != "[]" {
					t.Fatalf("real empty playlist: %s %v", body, err)
				}
			} else if err == nil || tracks != nil {
				t.Fatalf("response must fail, not return an empty list: %s", fixture.body)
			}
		}
	}
}

func TestReadPlaylistBatchesAndKeepsOrder(t *testing.T) {
	var detail playlistDetail
	count := playlistBatchSize + 2
	detail.ID, detail.Count = 42, &count
	detail.Tracks = []playlistTrack{{ID: 1, Name: "embedded", Duration: 2500}}
	for i := 1; i <= count; i++ {
		detail.TrackIDs = append(detail.TrackIDs, playlistTrackID{ID: int64(i)})
	}
	body, _ := json.Marshal(map[string]interface{}{"playlist": detail})
	calls := 0
	_, tracks, err := readPlaylist(42, true, func(endpoint string, params map[string]interface{}) ([]byte, error) {
		if endpoint == playlistDetailURL {
			return body, nil
		}
		if endpoint != playlistSongsURL {
			t.Fatalf("unexpected endpoint: %s", endpoint)
		}
		calls++
		var ids []int64
		if err := json.Unmarshal([]byte(params["ids"].(string)), &ids); err != nil {
			t.Fatal(err)
		}
		if calls == 1 && len(ids) != playlistBatchSize || calls == 2 && len(ids) != 1 {
			t.Fatalf("incorrect page %d: %v", calls, ids)
		}
		tracks := make([]playlistTrack, 0, len(ids))
		for i := len(ids) - 1; i >= 0; i-- {
			tracks = append(tracks, playlistTrack{ID: ids[i], Name: fmt.Sprint(ids[i])})
		}
		return json.Marshal(map[string]interface{}{"songs": tracks})
	})
	if err != nil || len(tracks) != count || calls != 2 {
		t.Fatalf("playlist length=%d calls=%d error=%v", len(tracks), calls, err)
	}
	if tracks[0].Name != "embedded" || tracks[0].Duration != 2.5 {
		t.Fatal("embedded track was not normalized")
	}
	for i, track := range tracks {
		if track.ID != int64(i+1) {
			t.Fatalf("track order changed at index %d: %d", i, track.ID)
		}
	}
}

func TestReadPlaylistReportsFailedBatch(t *testing.T) {
	want := errors.New("Playlist API returned code: 503")
	_, tracks, err := readPlaylist(42, true, func(endpoint string, _ map[string]interface{}) ([]byte, error) {
		if endpoint == playlistDetailURL {
			return []byte(`{"playlist":{"id":42,"trackCount":2,"tracks":[{"id":1}],"trackIds":[{"id":1},{"id":2}]}}`), nil
		}
		return nil, want
	})
	if !errors.Is(err, want) || tracks != nil {
		t.Fatalf("failed batch was silently dropped: %v %v", tracks, err)
	}
}

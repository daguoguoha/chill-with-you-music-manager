// SPDX-License-Identifier: GPL-3.0-or-later
package main

import (
	"context"
	"encoding/json"
	"fmt"
	"net/url"
	"strconv"
	"time"

	"github.com/go-musicfox/netease-music/util"
)

const (
	playlistDetailURL = "https://music.163.com/weapi/v3/playlist/detail"
	playlistSongsURL  = "https://music.163.com/weapi/v3/song/detail"
	playlistBatchSize = 500
)

type playlistTrack struct {
	ID       int64   `json:"id"`
	Name     string  `json:"name"`
	Duration float64 `json:"dt"`
	Artists  []struct {
		Name string `json:"name"`
	} `json:"ar"`
	Album struct {
		ID    int64  `json:"id"`
		Name  string `json:"name"`
		Cover string `json:"picUrl"`
	} `json:"al"`
}

type playlistTrackID struct {
	ID int64 `json:"id"`
}

type playlistDetail struct {
	ID        int64             `json:"id"`
	Name      string            `json:"name"`
	Count     *int              `json:"trackCount"`
	Cover     string            `json:"coverImgUrl"`
	CreatorID int64             `json:"userId"`
	Tracks    []playlistTrack   `json:"tracks"`
	TrackIDs  []playlistTrackID `json:"trackIds"`
}

type playlistRequest func(endpoint string, params map[string]interface{}) ([]byte, error)

func requestPlaylist(ctx context.Context, endpoint string, params map[string]interface{}) ([]byte, error) {
	jar := util.GetGlobalCookieJar()
	target, err := url.Parse(endpoint)
	if err != nil {
		return nil, &songRequestError{Kind: "RESPONSE"}
	}
	params["csrf_token"] = util.CookieValueByName(jar.Cookies(target), "__csrf", "")
	form, err := util.ApiParamsEncode(params)
	if err != nil {
		return nil, &songRequestError{Kind: "RESPONSE"}
	}
	code, body, err := postNeteaseForm(ctx, newSongClient(jar, endpoint == playlistSongsURL), endpoint, form, 16<<20)
	if err != nil {
		return nil, err
	}
	if code != 200 {
		return nil, fmt.Errorf("Playlist API returned code: %.0f", code)
	}
	return body, nil
}

func fetchPlaylist(id int64, all bool) (playlistDetail, []SongInfo, error) {
	ctx, cancel := context.WithTimeout(context.Background(), 45*time.Second)
	defer cancel()
	return readPlaylist(id, all, func(endpoint string, params map[string]interface{}) ([]byte, error) {
		return requestPlaylist(ctx, endpoint, params)
	})
}

func readPlaylist(id int64, all bool, request playlistRequest) (playlistDetail, []SongInfo, error) {
	var result struct {
		Playlist playlistDetail `json:"playlist"`
	}
	badResponse := &songRequestError{Kind: "RESPONSE"}
	body, err := request(playlistDetailURL, map[string]interface{}{"id": strconv.FormatInt(id, 10), "n": "1000", "s": "0"})
	if err != nil {
		return playlistDetail{}, nil, err
	}
	if json.Unmarshal(body, &result) != nil {
		return playlistDetail{}, nil, badResponse
	}
	p := result.Playlist
	if id <= 0 || p.ID != id || p.Count == nil || *p.Count < 0 || p.Tracks == nil {
		return playlistDetail{}, nil, badResponse
	}

	if !all || *p.Count == 0 {
		songs, err := normalizePlaylistTracks(p.Tracks)
		if err != nil || (*p.Count > 0 && len(songs) == 0) {
			return playlistDetail{}, nil, badResponse
		}
		return p, songs, nil
	}
	if len(p.TrackIDs) == 0 {
		// The detail payload alone is sufficient when it contains every track.
		if len(p.Tracks) != *p.Count {
			return playlistDetail{}, nil, badResponse
		}
		songs, err := normalizePlaylistTracks(p.Tracks)
		return p, songs, err
	}

	byID := make(map[int64]playlistTrack, len(p.TrackIDs))
	for _, track := range p.Tracks {
		if track.ID <= 0 {
			return playlistDetail{}, nil, badResponse
		}
		byID[track.ID] = track
	}
	missing := make([]playlistTrackID, 0)
	for _, track := range p.TrackIDs {
		if track.ID <= 0 {
			return playlistDetail{}, nil, badResponse
		}
		if _, ok := byID[track.ID]; !ok {
			missing = append(missing, track)
		}
	}
	for i := 0; i < len(missing); i += playlistBatchSize {
		end := i + playlistBatchSize
		if end > len(missing) {
			end = len(missing)
		}
		ids := missing[i:end]
		payload, err := json.Marshal(ids)
		if err != nil {
			return playlistDetail{}, nil, badResponse
		}
		values := make([]int64, len(ids))
		for j, item := range ids {
			values[j] = item.ID
		}
		list, err := json.Marshal(values)
		if err != nil {
			return playlistDetail{}, nil, badResponse
		}
		var batch struct {
			Songs []playlistTrack `json:"songs"`
		}
		body, err := request(playlistSongsURL, map[string]interface{}{"c": string(payload), "ids": string(list)})
		if err != nil {
			return playlistDetail{}, nil, err
		}
		if json.Unmarshal(body, &batch) != nil || batch.Songs == nil {
			return playlistDetail{}, nil, badResponse
		}
		for _, track := range batch.Songs {
			if track.ID <= 0 {
				return playlistDetail{}, nil, badResponse
			}
			byID[track.ID] = track
		}
	}
	ordered := make([]playlistTrack, 0, len(p.TrackIDs))
	for _, item := range p.TrackIDs {
		if track, ok := byID[item.ID]; ok {
			ordered = append(ordered, track)
		}
	}
	if len(ordered) == 0 {
		return playlistDetail{}, nil, badResponse
	}
	songs, err := normalizePlaylistTracks(ordered)
	return p, songs, err
}

func normalizePlaylistTracks(tracks []playlistTrack) ([]SongInfo, error) {
	songs := make([]SongInfo, 0, len(tracks))
	for _, track := range tracks {
		if track.ID <= 0 {
			return nil, &songRequestError{Kind: "RESPONSE"}
		}
		artists := make([]string, 0, len(track.Artists))
		for _, artist := range track.Artists {
			artists = append(artists, artist.Name)
		}
		songs = append(songs, SongInfo{ID: track.ID, Name: track.Name, Duration: track.Duration / 1000,
			Artists: artists, Album: track.Album.Name, AlbumID: track.Album.ID, CoverUrl: track.Album.Cover})
	}
	return songs, nil
}

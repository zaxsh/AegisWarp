package main

import (
	"bytes"
	"encoding/binary"
	"testing"
)

func TestObfuscationRoundtrip(t *testing.T) {
	p := DefaultObfuscationParams()
	junk, err := GenerateJunkPackets(p)
	if err != nil || len(junk) != p.Jc {
		t.Fatalf("expected %d junk packets, got %d (err=%v)", p.Jc, len(junk), err)
	}

	orig := make([]byte, 32)
	binary.LittleEndian.PutUint32(orig[:4], 4)
	copy(orig[4:], []byte("wireguard-payload-bytes"))

	enc, err := EncodeObfuscatedDataPacket(orig, p)
	if err != nil {
		t.Fatalf("encode failed: %v", err)
	}
	dec, err := DecodeObfuscatedDataPacket(enc, p)
	if err != nil {
		t.Fatalf("decode failed: %v", err)
	}
	if !bytes.Equal(orig, dec) {
		t.Fatalf("roundtrip mismatch")
	}
}

func TestMasqueCapsuleRoundtrip(t *testing.T) {
	payload := bytes.Repeat([]byte{0x42}, 300)
	capsule := EncodeMasqueCapsule(payload)
	decoded, err := DecodeMasqueCapsule(capsule)
	if err != nil {
		t.Fatalf("decode failed: %v", err)
	}
	if !bytes.Equal(payload, decoded) {
		t.Fatalf("masque capsule payload mismatch")
	}
}

func TestRankCandidates(t *testing.T) {
	ranked := ScoreAndRankCandidates([]ProbeCandidateScore{
		{Endpoint: "162.159.192.2", Port: 2408, RttMs: 90, JitterMs: 10, PacketLossPercent: 2, HandshakeSucceeded: true},
		{Endpoint: "162.159.192.1", Port: 2408, RttMs: 14, JitterMs: 1, PacketLossPercent: 0, HandshakeSucceeded: true},
		{Endpoint: "162.159.192.3", Port: 2408, RttMs: 5, JitterMs: 0, PacketLossPercent: 0, HandshakeSucceeded: false},
	})
	if ranked[0].Endpoint != "162.159.192.1" {
		t.Fatalf("expected lowest score 162.159.192.1, got %s", ranked[0].Endpoint)
	}
}

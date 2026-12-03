package main

import (
	"crypto/rand"
	"encoding/binary"
	"errors"
	"math/big"
)

type ObfuscationParams struct {
	Jc   int
	Jmin int
	Jmax int
	S1   int
	S2   int
	H1   uint32
	H2   uint32
	H3   uint32
	H4   uint32
}

func DefaultObfuscationParams() ObfuscationParams {
	return ObfuscationParams{
		Jc:   4,
		Jmin: 32,
		Jmax: 96,
		S1:   16,
		S2:   24,
		H1:   0x10101011,
		H2:   0x20202022,
		H3:   0x30303033,
		H4:   0x40404044,
	}
}

func GenerateJunkPackets(p ObfuscationParams) ([][]byte, error) {
	if p.Jc <= 0 {
		return nil, nil
	}
	minLen := p.Jmin
	if minLen < 4 {
		minLen = 4
	}
	maxLen := p.Jmax
	if maxLen < minLen {
		maxLen = minLen
	}

	out := make([][]byte, 0, p.Jc)
	span := big.NewInt(int64(maxLen - minLen + 1))
	for i := 0; i < p.Jc; i++ {
		delta, err := rand.Int(rand.Reader, span)
		if err != nil {
			return nil, err
		}
		pktLen := minLen + int(delta.Int64())
		pkt := make([]byte, pktLen)
		if _, err := rand.Read(pkt); err != nil {
			return nil, err
		}
		// Ensure junk packet does not collide with WireGuard types 1..4
		pkt[0] = 0xAA
		out = append(out, pkt)
	}
	return out, nil
}

func EncodeObfuscatedDataPacket(payload []byte, p ObfuscationParams) ([]byte, error) {
	if len(payload) < 4 {
		return nil, errors.New("payload too short")
	}
	pad := p.S2
	if pad < 0 {
		pad = 0
	}
	out := make([]byte, pad+len(payload))
	if pad > 0 {
		if _, err := rand.Read(out[:pad]); err != nil {
			return nil, err
		}
	}
	copy(out[pad:], payload)
	binary.LittleEndian.PutUint32(out[pad:pad+4], p.H4)
	return out, nil
}

func DecodeObfuscatedDataPacket(packet []byte, p ObfuscationParams) ([]byte, error) {
	pad := p.S2
	if pad < 0 {
		pad = 0
	}
	if len(packet) < pad+4 {
		return nil, errors.New("obfuscated packet too short")
	}
	if binary.LittleEndian.Uint32(packet[pad:pad+4]) != p.H4 {
		return nil, errors.New("unexpected obfuscated data header")
	}
	out := make([]byte, len(packet)-pad)
	copy(out, packet[pad:])
	binary.LittleEndian.PutUint32(out[:4], 4) // Restore WireGuard data type = 4
	return out, nil
}

package main

import (
	"encoding/binary"
	"errors"
)

const MasqueDatagramCapsuleType uint64 = 0x00

// EncodeMasqueCapsule encodes an RFC 9298 HTTP/3 Datagram Capsule (Type=0, ContextID=0, Payload).
func EncodeMasqueCapsule(payload []byte) []byte {
	out := make([]byte, 0, 12+len(payload))
	out = appendVarInt(out, MasqueDatagramCapsuleType)
	out = appendVarInt(out, uint64(1+len(payload))) // 1-byte ContextID=0 + payload
	out = append(out, 0x00)                         // ContextID = 0
	out = append(out, payload...)
	return out
}

func DecodeMasqueCapsule(capsule []byte) ([]byte, error) {
	typ, n1, err := readVarInt(capsule)
	if err != nil {
		return nil, err
	}
	if typ != MasqueDatagramCapsuleType {
		return nil, errors.New("unsupported capsule type")
	}
	length, n2, err := readVarInt(capsule[n1:])
	if err != nil {
		return nil, err
	}
	start := n1 + n2
	if uint64(len(capsule)-start) < length || length < 1 {
		return nil, errors.New("truncated capsule payload")
	}
	if capsule[start] != 0x00 {
		return nil, errors.New("non-zero capsule context id")
	}
	payload := make([]byte, length-1)
	copy(payload, capsule[start+1:start+int(length)])
	return payload, nil
}

func appendVarInt(dst []byte, v uint64) []byte {
	switch {
	case v < (1 << 6):
		return append(dst, byte(v))
	case v < (1 << 14):
		var b [2]byte
		binary.BigEndian.PutUint16(b[:], uint16(v)|0x4000)
		return append(dst, b[:]...)
	case v < (1 << 30):
		var b [4]byte
		binary.BigEndian.PutUint32(b[:], uint32(v)|0x80000000)
		return append(dst, b[:]...)
	default:
		var b [8]byte
		binary.BigEndian.PutUint64(b[:], v|0xC000000000000000)
		return append(dst, b[:]...)
	}
}

func readVarInt(src []byte) (uint64, int, error) {
	if len(src) == 0 {
		return 0, 0, errors.New("empty varint")
	}
	prefix := src[0] >> 6
	n := 1 << prefix
	if len(src) < n {
		return 0, 0, errors.New("truncated varint")
	}
	switch n {
	case 1:
		return uint64(src[0] & 0x3F), 1, nil
	case 2:
		return uint64(binary.BigEndian.Uint16(src[:2]) & 0x3FFF), 2, nil
	case 4:
		return uint64(binary.BigEndian.Uint32(src[:4]) & 0x3FFFFFFF), 4, nil
	default:
		return binary.BigEndian.Uint64(src[:8]) & 0x3FFFFFFFFFFFFFFF, 8, nil
	}
}

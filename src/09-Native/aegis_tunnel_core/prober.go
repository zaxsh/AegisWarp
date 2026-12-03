package main

import "sort"

type ProbeCandidateScore struct {
	Endpoint           string
	Port               int
	RttMs              float64
	JitterMs           float64
	PacketLossPercent  float64
	HandshakeSucceeded bool
	CompositeScore     float64
}

func ScoreAndRankCandidates(candidates []ProbeCandidateScore) []ProbeCandidateScore {
	ranked := make([]ProbeCandidateScore, len(candidates))
	copy(ranked, candidates)
	for i := range ranked {
		penalty := 0.0
		if !ranked[i].HandshakeSucceeded {
			penalty = 10000.0
		}
		ranked[i].CompositeScore = penalty + ranked[i].RttMs + (ranked[i].JitterMs * 2.0) + (ranked[i].PacketLossPercent * 50.0)
	}
	sort.SliceStable(ranked, func(i, j int) bool {
		return ranked[i].CompositeScore < ranked[j].CompositeScore
	})
	return ranked
}

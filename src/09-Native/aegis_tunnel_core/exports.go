package main

import "C"

//export AegisTunnelCoreVersion
func AegisTunnelCoreVersion() C.int {
	return 1
}

func main() {}

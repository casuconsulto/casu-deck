package cast

import (
	"fmt"
	"net"
	"net/url"
	"sort"
	"sync"
	"time"
)

// Pairing fallback (oz dec 18 13:27 cst: buttons did
// nothing, ssdp got zero answers on his lan even though
// chrome casting worked -- chrome cast is not ssdp, and
// plenty of aps drop multicast while unicast flows).
// association therefore has three rungs: ssdp discovery,
// then a unicast subnet scan probing ecp device-info on
// port 8060 across each local private /24, then manual
// ip. a found tv is persisted ([cast] ip + device) by
// the daemon so pairing is a one-time act, not a ritual.

// localNets lists private ipv4 /24s this machine sits
// on, one per interface address. cgnat (tailscale
// 100.64/10), loopback, and link-local are excluded:
// no tv lives there and scanning them is noise.
func localNets() []net.IP {
	ifaces, err := net.Interfaces()
	if err != nil {
		return nil
	}
	seen := map[string]bool{}
	var nets []net.IP
	for _, ifc := range ifaces {
		if ifc.Flags&net.FlagUp == 0 ||
			ifc.Flags&net.FlagLoopback != 0 {
			continue
		}
		addrs, err := ifc.Addrs()
		if err != nil {
			continue
		}
		for _, a := range addrs {
			ipnet, ok := a.(*net.IPNet)
			if !ok {
				continue
			}
			ip := ipnet.IP.To4()
			if ip == nil || !isPrivateLAN(ip) {
				continue
			}
			base := net.IPv4(ip[0], ip[1], ip[2], 0)
			if seen[base.String()] {
				continue
			}
			seen[base.String()] = true
			nets = append(nets, base)
		}
	}
	sort.Slice(nets, func(i, j int) bool {
		return nets[i].String() < nets[j].String()
	})
	return nets
}

func isPrivateLAN(ip net.IP) bool {
	ip = ip.To4()
	if ip == nil {
		return false
	}
	switch {
	case ip[0] == 10:
		return true
	case ip[0] == 172 && ip[1] >= 16 && ip[1] <= 31:
		return true
	case ip[0] == 192 && ip[1] == 168:
		return true
	}
	return false
}

// scanHosts expands /24 bases to host addresses,
// excluding .0/.255 and this machine's own addresses.
func scanHosts(bases []net.IP, own map[string]bool) []string {
	var hosts []string
	for _, base := range bases {
		b := base.To4()
		for i := 1; i < 255; i++ {
			ip := net.IPv4(b[0], b[1], b[2], byte(i))
			if own[ip.String()] {
				continue
			}
			hosts = append(hosts, ip.String())
		}
	}
	return hosts
}

func ownIPs() map[string]bool {
	own := map[string]bool{}
	ifaces, err := net.Interfaces()
	if err != nil {
		return own
	}
	for _, ifc := range ifaces {
		addrs, err := ifc.Addrs()
		if err != nil {
			continue
		}
		for _, a := range addrs {
			if ipnet, ok := a.(*net.IPNet); ok {
				if ip := ipnet.IP.To4(); ip != nil {
					own[ip.String()] = true
				}
			}
		}
	}
	return own
}

// probeECP asks one host for device-info with a short
// bound; a roku answers with serial/model fields, which
// is what makes it a tv candidate and not some other
// thing squatting on 8060.
func probeECP(host string, timeout time.Duration) (Device, DeviceInfo, bool) {
	base := "http://" + net.JoinHostPort(host, "8060")
	client := NewClient(base)
	client.HTTP.Timeout = timeout
	info, err := client.DeviceInfo()
	if err != nil {
		return Device{}, DeviceInfo{}, false
	}
	if info.SerialNumber == "" && info.ModelName == "" {
		return Device{}, DeviceInfo{}, false
	}
	return Device{Base: base}, info, true
}

// ScanLAN probes every local private /24 for ecp. it is
// the pairing rung, run on find-tv / first connect when
// ssdp is silent -- never on a poll loop.
func ScanLAN() []Device {
	return scanLAN(localNets(), ownIPs(), probeECP)
}

func scanLAN(bases []net.IP, own map[string]bool,
	probe func(string, time.Duration) (Device, DeviceInfo, bool)) []Device {
	hosts := scanHosts(bases, own)
	if len(hosts) == 0 {
		return nil
	}
	var mu sync.Mutex
	var found []Device
	sem := make(chan struct{}, 128)
	var wg sync.WaitGroup
	for _, host := range hosts {
		wg.Add(1)
		sem <- struct{}{}
		go func(host string) {
			defer wg.Done()
			defer func() { <-sem }()
			if dev, _, ok := probe(host, 700*time.Millisecond); ok {
				mu.Lock()
				found = append(found, dev)
				mu.Unlock()
			}
		}(host)
	}
	wg.Wait()
	sort.Slice(found, func(i, j int) bool {
		return found[i].Base < found[j].Base
	})
	return found
}

func hostOf(base string) string {
	u, err := url.Parse(base)
	if err != nil {
		return ""
	}
	return u.Hostname()
}

// noTVError is the honest end of all three rungs, with
// the manual path spelled out where oz can act on it.
func noTVError() error {
	return fmt.Errorf(
		"no roku tv found: ssdp discovery got no " +
			"answers and a subnet scan for ecp " +
			"(port 8060) found nothing. check: tv on, " +
			"same network as this laptop. or associate " +
			"manually: on the tv, settings > network > " +
			"about shows its ip address -- enter it in " +
			"the cast window (or [cast] ip in " +
			"laplaya-remote.ini)")
}

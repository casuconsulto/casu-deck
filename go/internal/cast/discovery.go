package cast

import (
	"bufio"
	"fmt"
	"net"
	"net/url"
	"strings"
	"time"
)

// ssdp discovery (docs/la-cast.md): m-search for
// ST: roku:ecp on the ssdp multicast group, collect
// LOCATION + USN from every answer. multiple tvs: the
// persisted [cast] device (usn/serial) picks; a single
// answer needs no pick; several with no pick is a named
// error listing them, never a coin flip.
const (
	ssdpAddr = "239.255.255.250:1900"
	// discoveryWindow bounds one m-search round. tvs
	// answer in well under a second on a lan; the window
	// is for the slow/straggler case, and a command that
	// finds nothing says so after it, honestly.
	discoveryWindow = 2500 * time.Millisecond
)

const mSearch = "M-SEARCH * HTTP/1.1\r\n" +
	"HOST: 239.255.255.250:1900\r\n" +
	"MAN: \"ssdp:discover\"\r\n" +
	"MX: 2\r\n" +
	"ST: roku:ecp\r\n" +
	"\r\n"

// Discover sends m-search from every local ipv4
// interface and collects answers for the window. the
// per-interface bind matters on windows: a socket bound
// to :0 sends multicast out whichever interface routing
// picks (tailscale/virtual adapters included), and the
// tv never hears it -- oz dec 18: zero answers while
// chrome casting worked. each interface also gets a
// limited-broadcast copy, for aps that drop multicast
// but pass broadcast. duplicate answers dedupe by usn,
// else by location.
func Discover(window time.Duration) ([]Device, error) {
	if window <= 0 {
		window = discoveryWindow
	}
	dst, err := net.ResolveUDPAddr("udp4", ssdpAddr)
	if err != nil {
		return nil, fmt.Errorf(
			"cast discovery: resolve %s: %w", ssdpAddr, err)
	}
	bcast := &net.UDPAddr{
		IP: net.IPv4bcast, Port: 1900}
	var conns []net.PacketConn
	for ip := range ownIPs() {
		if !isPrivateLAN(net.ParseIP(ip)) {
			continue
		}
		conn, err := net.ListenPacket("udp4", ip+":0")
		if err == nil {
			conns = append(conns, conn)
		}
	}
	if len(conns) == 0 {
		conn, err := net.ListenPacket("udp4", ":0")
		if err != nil {
			return nil, fmt.Errorf(
				"cast discovery: udp listen: %w", err)
		}
		conns = append(conns, conn)
	}
	defer func() {
		for _, c := range conns {
			c.Close()
		}
	}()
	send := func() {
		for _, c := range conns {
			_, _ = c.WriteTo([]byte(mSearch), dst)
			_, _ = c.WriteTo([]byte(mSearch), bcast)
		}
	}
	send()
	// a second send mid-window: udp, and some tvs only
	// answer the retry. cheap insurance, same window.
	go func() {
		time.Sleep(window / 2)
		send()
	}()
	deadline := time.Now().Add(window)
	type answer struct{ dev Device }
	answers := make(chan Device, 64)
	for _, c := range conns {
		_ = c.SetReadDeadline(deadline)
		go func(c net.PacketConn) {
			buf := make([]byte, 8192)
			for {
				n, _, err := c.ReadFrom(buf)
				if err != nil {
					return
				}
				if dev, ok := ParseSSDPResponse(
					string(buf[:n])); ok {
					answers <- dev
				}
			}
		}(c)
	}
	seen := map[string]bool{}
	var devices []Device
	timer := time.NewTimer(window)
	defer timer.Stop()
	for {
		select {
		case dev := <-answers:
			key := dev.USN
			if key == "" {
				key = dev.Location
			}
			if !seen[key] {
				seen[key] = true
				devices = append(devices, dev)
			}
		case <-timer.C:
			return devices, nil
		}
	}
}

// ParseSSDPResponse parses one ssdp reply: LOCATION (the
// ecp root) + USN (identity). headers are case-insensitive;
// a reply without a usable location is not a device.
func ParseSSDPResponse(raw string) (Device, bool) {
	var location, usn string
	sc := bufio.NewScanner(strings.NewReader(raw))
	for sc.Scan() {
		line := sc.Text()
		name, value, ok := strings.Cut(line, ":")
		if !ok {
			continue
		}
		switch strings.ToLower(strings.TrimSpace(name)) {
		case "location":
			location = strings.TrimSpace(value)
		case "usn":
			usn = strings.TrimSpace(value)
		}
	}
	base, ok := ecpBase(location)
	if !ok {
		return Device{}, false
	}
	return Device{Base: base, USN: usn, Location: location}, true
}

// ecpBase normalizes a location/manual address to the
// ecp root: scheme://host:8060, path dropped (roku
// locations are http://<ip>:8060/ already; a manual ip
// may be bare, host:port, or a full url).
func ecpBase(raw string) (string, bool) {
	s := strings.TrimSpace(raw)
	if s == "" {
		return "", false
	}
	if !strings.Contains(s, "://") {
		s = "http://" + s
	}
	u, err := url.Parse(s)
	if err != nil || u.Hostname() == "" {
		return "", false
	}
	host := u.Hostname()
	port := u.Port()
	if port == "" {
		port = "8060"
	}
	return "http://" + net.JoinHostPort(host, port), true
}

// ManualDevice builds the device for a [cast] ip
// override, which bypasses discovery entirely (client
// isolation, weird networks).
func ManualDevice(ip string) (Device, error) {
	base, ok := ecpBase(ip)
	if !ok {
		return Device{}, fmt.Errorf(
			"[cast] ip %q is not an ip/host/url", ip)
	}
	return Device{Base: base}, nil
}

// PickDevice chooses among discovered devices: the
// persisted identity ([cast] device, matched against
// usn or the serial inside it) wins; one device needs no
// pick; several with no match is a named error.
func PickDevice(devices []Device, want string) (Device, error) {
	if len(devices) == 0 {
		return Device{}, fmt.Errorf(
			"cast discovery found no roku tv on the lan " +
				"(ssdp roku:ecp, no answers). check: tv " +
				"on and on the same network, or set " +
				"[cast] ip in laplaya-remote.ini to " +
				"bypass discovery")
	}
	want = strings.TrimSpace(want)
	if want != "" {
		for _, d := range devices {
			if d.USN == want ||
				strings.Contains(d.USN, want) {
				return d, nil
			}
		}
		return Device{}, fmt.Errorf(
			"cast discovery found %d roku(s) but none "+
				"matches [cast] device %q (found: %s)",
			len(devices), want, deviceList(devices))
	}
	if len(devices) == 1 {
		return devices[0], nil
	}
	return Device{}, fmt.Errorf(
		"cast discovery found %d roku tvs and [cast] "+
			"device does not say which: %s -- set "+
			"[cast] device to one usn/serial, or "+
			"[cast] ip to bypass discovery",
		len(devices), deviceList(devices))
}

func deviceList(devices []Device) string {
	parts := make([]string, len(devices))
	for i, d := range devices {
		parts[i] = d.Base
		if d.USN != "" {
			parts[i] += " (" + d.USN + ")"
		}
	}
	return strings.Join(parts, ", ")
}

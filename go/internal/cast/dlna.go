package cast

// DLNA media-server fallback (oz dec 18 14:10 cst:
// shared tv, no installing media assistant). roku has
// no push-a-url api without a receiver channel and is
// not a dlna renderer (no AVTransport) -- but Roku
// Media Player, preinstalled on some tvs, browses dlna
// servers. so the daemon becomes a tiny dlna server
// publishing the cast track(s); the tv pulls. pull
// model: oz picks the track once in Roku Media Player
// (star > set favorite dlna server makes later visits
// land on it). res urls point straight at the track's
// audio_url -- the tv fetches casuconsulto itself.

import (
	"crypto/rand"
	"encoding/hex"
	"encoding/xml"
	"fmt"
	"io"
	"net"
	"net/http"
	"sort"
	"strings"
	"sync"
	"time"
)

const dlnaFriendlyName = "la.cast (casu-deck)"

type dlnaServer struct {
	mu     sync.Mutex
	tracks []Track
	name   string // container title (queue/playlist)
	udn    string
	srv    *http.Server
	ln     net.Listener
	udp    *net.UDPConn
	base   string // http://<lan ip>:<port>
	done   chan struct{}
}

func newDLNAServer() *dlnaServer {
	b := make([]byte, 8)
	_, _ = rand.Read(b)
	return &dlnaServer{
		udn:  "uuid:la-cast-" + hex.EncodeToString(b),
		done: make(chan struct{}),
	}
}

// lanIPv4: first private non-loopback ipv4, the
// address the tv can reach us at. "" = none found.
func lanIPv4() string {
	ifaces, err := net.Interfaces()
	if err != nil {
		return ""
	}
	var cands []string
	for _, ifc := range ifaces {
		if ifc.Flags&net.FlagUp == 0 ||
			ifc.Flags&net.FlagLoopback != 0 {
			continue
		}
		addrs, _ := ifc.Addrs()
		for _, a := range addrs {
			ipn, ok := a.(*net.IPNet)
			if !ok {
				continue
			}
			ip := ipn.IP.To4()
			if ip != nil && isPrivateLAN(ip) {
				cands = append(cands, ip.String())
			}
		}
	}
	sort.Strings(cands)
	if len(cands) == 0 {
		return ""
	}
	return cands[0]
}

// start binds http (ephemeral port) + ssdp responder.
// idempotent. windows firewall may prompt on first
// bind; the caller names that in its message.
func (d *dlnaServer) start() error {
	d.mu.Lock()
	defer d.mu.Unlock()
	if d.srv != nil {
		return nil
	}
	ip := lanIPv4()
	if ip == "" {
		return fmt.Errorf("no private lan ipv4 " +
			"address for the dlna server")
	}
	ln, err := net.Listen("tcp", ":0")
	if err != nil {
		return fmt.Errorf("dlna http listen: %w", err)
	}
	d.ln = ln
	d.base = fmt.Sprintf("http://%s:%d", ip,
		ln.Addr().(*net.TCPAddr).Port)
	mux := http.NewServeMux()
	mux.HandleFunc("/dlna/description.xml",
		d.handleDescription)
	mux.HandleFunc("/dlna/cd.xml", d.handleSCPD)
	mux.HandleFunc("/dlna/cm.xml", d.handleSCPD)
	mux.HandleFunc("/dlna/control", d.handleControl)
	d.srv = &http.Server{Handler: mux}
	go func() { _ = d.srv.Serve(ln) }()
	go d.ssdpLoop()
	return nil
}

func (d *dlnaServer) publish(tracks []Track) {
	d.publishNamed(tracks, "la.cast")
}

// publishNamed: whole queue/playlist as one container;
// Roku Media Player plays a container sequentially.
func (d *dlnaServer) publishNamed(tracks []Track, name string) {
	d.mu.Lock()
	defer d.mu.Unlock()
	d.tracks = append([]Track(nil), tracks...)
	if name == "" {
		name = "la.cast"
	}
	d.name = name
}

func (d *dlnaServer) containerName() string {
	d.mu.Lock()
	defer d.mu.Unlock()
	if d.name == "" {
		return "la.cast"
	}
	return d.name
}

func (d *dlnaServer) snapshot() []Track {
	d.mu.Lock()
	defer d.mu.Unlock()
	return append([]Track(nil), d.tracks...)
}

func (d *dlnaServer) descriptionXML() string {
	return `<?xml version="1.0"?>` +
		`<root xmlns="urn:schemas-upnp-org:device-1-0">` +
		`<specVersion><major>1</major><minor>0</minor></specVersion>` +
		`<device>` +
		`<deviceType>urn:schemas-upnp-org:device:MediaServer:1</deviceType>` +
		`<friendlyName>` + dlnaFriendlyName + `</friendlyName>` +
		`<manufacturer>casu consulto</manufacturer>` +
		`<modelName>la.cast</modelName>` +
		`<UDN>` + d.udn + `</UDN>` +
		`<serviceList>` +
		serviceXML("ContentDirectory", "cd") +
		serviceXML("ConnectionManager", "cm") +
		`</serviceList></device></root>`
}

func serviceXML(name, short string) string {
	return `<service><serviceType>urn:schemas-upnp-org:service:` +
		name + `:1</serviceType><serviceId>urn:upnp-org:serviceId:` +
		name + `</serviceId><SCPDURL>/dlna/` + short +
		`.xml</SCPDURL><controlURL>/dlna/control</controlURL>` +
		`<eventSubURL>/dlna/event</eventSubURL></service>`
}

func (d *dlnaServer) handleDescription(
	w http.ResponseWriter, r *http.Request) {
	w.Header().Set("Content-Type", "text/xml")
	_, _ = io.WriteString(w, d.descriptionXML())
}

const scpdXML = `<?xml version="1.0"?>` +
	`<scpd xmlns="urn:schemas-upnp-org:service-1-0">` +
	`<specVersion><major>1</major><minor>0</minor></specVersion>` +
	`<actionList>` +
	`<action><name>Browse</name><argumentList>` +
	`<argument><name>ObjectID</name><direction>in</direction>` +
	`<relatedStateVariable>A_ARG_TYPE_ObjectID</relatedStateVariable></argument>` +
	`<argument><name>BrowseFlag</name><direction>in</direction>` +
	`<relatedStateVariable>A_ARG_TYPE_BrowseFlag</relatedStateVariable></argument>` +
	`<argument><name>Filter</name><direction>in</direction>` +
	`<relatedStateVariable>A_ARG_TYPE_Filter</relatedStateVariable></argument>` +
	`<argument><name>StartingIndex</name><direction>in</direction>` +
	`<relatedStateVariable>A_ARG_TYPE_Index</relatedStateVariable></argument>` +
	`<argument><name>RequestedCount</name><direction>in</direction>` +
	`<relatedStateVariable>A_ARG_TYPE_Count</relatedStateVariable></argument>` +
	`<argument><name>SortCriteria</name><direction>in</direction>` +
	`<relatedStateVariable>A_ARG_TYPE_SortCriteria</relatedStateVariable></argument>` +
	`<argument><name>Result</name><direction>out</direction>` +
	`<relatedStateVariable>A_ARG_TYPE_Result</relatedStateVariable></argument>` +
	`<argument><name>NumberReturned</name><direction>out</direction>` +
	`<relatedStateVariable>A_ARG_TYPE_Count</relatedStateVariable></argument>` +
	`<argument><name>TotalMatches</name><direction>out</direction>` +
	`<relatedStateVariable>A_ARG_TYPE_Count</relatedStateVariable></argument>` +
	`<argument><name>UpdateID</name><direction>out</direction>` +
	`<relatedStateVariable>A_ARG_TYPE_UpdateID</relatedStateVariable></argument>` +
	`</argumentList></action>` +
	`<action><name>GetSystemUpdateID</name><argumentList>` +
	`<argument><name>Id</name><direction>out</direction>` +
	`<relatedStateVariable>SystemUpdateID</relatedStateVariable></argument>` +
	`</argumentList></action></actionList>` +
	`<serviceStateTable>` +
	`<stateVariable sendEvents="no"><name>SystemUpdateID</name>` +
	`<dataType>ui4</dataType></stateVariable>` +
	`</serviceStateTable></scpd>`

func (d *dlnaServer) handleSCPD(
	w http.ResponseWriter, r *http.Request) {
	w.Header().Set("Content-Type", "text/xml")
	_, _ = io.WriteString(w, scpdXML)
}

func xmlEscape(s string) string {
	var b strings.Builder
	_ = xml.EscapeText(&b, []byte(s))
	return b.String()
}

func mimeFor(format string) string {
	switch format {
	case "mp3":
		return "audio/mpeg"
	case "m4a", "aac":
		return "audio/mp4"
	case "flac":
		return "audio/flac"
	case "wav":
		return "audio/wav"
	case "ogg", "opus":
		return "audio/ogg"
	}
	return "audio/mpeg"
}

// didl renders the published tracks as one container
// (id 0 root, id 1 the cast list) or single items.
func (d *dlnaServer) didl(objectID, flag string) (string, int) {
	tracks := d.snapshot()
	head := `<DIDL-Lite xmlns="urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/" ` +
		`xmlns:dc="http://purl.org/dc/elements/1.1/" ` +
		`xmlns:upnp="urn:schemas-upnp-org:metadata-1-0/upnp/">`
	container := func(id, parent, title string, n int) string {
		return fmt.Sprintf(
			`<container id="%s" parentID="%s" restricted="1" childCount="%d">`+
				`<dc:title>%s</dc:title>`+
				`<upnp:class>object.container.storageFolder</upnp:class></container>`,
			id, parent, n, xmlEscape(title))
	}
	item := func(i int, t Track) string {
		format, _ := songFormat(t.AudioURL)
		dur := ""
		if t.DurationMS > 0 {
			sec := int(t.DurationMS / 1000)
			dur = fmt.Sprintf(` duration="%d:%02d:%02d"`,
				sec/3600, (sec/60)%60, sec%60)
		}
		s := fmt.Sprintf(
			`<item id="t%d" parentID="1" restricted="1">`+
				`<dc:title>%s</dc:title>`,
			i, xmlEscape(t.Title))
		if t.Artist != "" {
			s += `<upnp:artist>` + xmlEscape(t.Artist) +
				`</upnp:artist><dc:creator>` +
				xmlEscape(t.Artist) + `</dc:creator>`
		}
		if t.Album != "" {
			s += `<upnp:album>` + xmlEscape(t.Album) +
				`</upnp:album>`
		}
		s += `<upnp:class>object.item.audioItem.musicTrack</upnp:class>` +
			fmt.Sprintf(`<res protocolInfo="http-get:*:%s:*"%s>%s</res></item>`,
				mimeFor(format), dur, xmlEscape(t.AudioURL))
		return s
	}
	var body string
	n := 0
	switch {
	case objectID == "0" && flag != "BrowseMetadata":
		body = container("1", "0", d.containerName(), len(tracks))
		n = 1
	case objectID == "0":
		body = container("0", "-1", dlnaFriendlyName, 1)
		n = 1
	case objectID == "1" && flag == "BrowseMetadata":
		body = container("1", "0", d.containerName(), len(tracks))
		n = 1
	case objectID == "1":
		for i, t := range tracks {
			body += item(i, t)
		}
		n = len(tracks)
	default:
		var idx int
		if _, err := fmt.Sscanf(objectID, "t%d", &idx); err == nil &&
			idx >= 0 && idx < len(tracks) {
			body = item(idx, tracks[idx])
			n = 1
		}
	}
	return head + body + `</DIDL-Lite>`, n
}

type soapEnvelope struct {
	Body struct {
		Inner string `xml:",innerxml"`
	} `xml:"Body"`
}

func soapField(inner, name string) string {
	open := "<" + name + ">"
	i := strings.Index(inner, open)
	if i < 0 {
		// namespaced variant <u:ObjectID>
		i = strings.Index(inner, ":"+name+">")
		if i < 0 {
			return ""
		}
		i = strings.Index(inner[i:], ">") + i + 1
	} else {
		i += len(open)
	}
	j := strings.Index(inner[i:], "</")
	if j < 0 {
		return ""
	}
	return strings.TrimSpace(inner[i : i+j])
}

func (d *dlnaServer) handleControl(
	w http.ResponseWriter, r *http.Request) {
	raw, _ := io.ReadAll(io.LimitReader(r.Body, 1<<20))
	action := r.Header.Get("SOAPAction")
	w.Header().Set("Content-Type", "text/xml; charset=utf-8")
	respond := func(name, inner string) {
		fmt.Fprintf(w, `<?xml version="1.0"?>`+
			`<s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/" `+
			`s:encodingStyle="http://schemas.xmlsoap.org/soap/encoding/">`+
			`<s:Body><u:%sResponse xmlns:u="urn:schemas-upnp-org:service:ContentDirectory:1">%s</u:%sResponse></s:Body></s:Envelope>`,
			name, inner, name)
	}
	switch {
	case strings.Contains(action, "#Browse") ||
		strings.Contains(string(raw), "Browse"):
		var env soapEnvelope
		_ = xml.Unmarshal(raw, &env)
		oid := soapField(env.Body.Inner, "ObjectID")
		flag := soapField(env.Body.Inner, "BrowseFlag")
		if oid == "" {
			oid = "0"
		}
		result, n := d.didl(oid, flag)
		respond("Browse", fmt.Sprintf(
			`<Result>%s</Result><NumberReturned>%d</NumberReturned>`+
				`<TotalMatches>%d</TotalMatches><UpdateID>1</UpdateID>`,
			xmlEscape(result), n, n))
	case strings.Contains(action, "GetSystemUpdateID"):
		respond("GetSystemUpdateID", `<Id>1</Id>`)
	case strings.Contains(action, "GetSearchCapabilities"):
		respond("GetSearchCapabilities",
			`<SearchCaps></SearchCaps>`)
	case strings.Contains(action, "GetSortCapabilities"):
		respond("GetSortCapabilities",
			`<SortCaps></SortCaps>`)
	default:
		// ConnectionManager GetProtocolInfo etc:
		// empty-but-valid keeps strict clients calm.
		respond("GetProtocolInfo",
			`<Source>http-get:*:audio/mpeg:*</Source><Sink></Sink>`)
	}
}

// ssdpLoop answers M-SEARCH for the media server and
// sends periodic alive notifies. best-effort: if the
// multicast join fails (firewall/ap), http still
// serves and manual browsing may still find us via
// the tv's own discovery retry.
func (d *dlnaServer) ssdpLoop() {
	addr := &net.UDPAddr{
		IP: net.ParseIP("239.255.255.250"), Port: 1900}
	conn, err := net.ListenMulticastUDP("udp4", nil, addr)
	if err != nil {
		return
	}
	d.mu.Lock()
	d.udp = conn
	d.mu.Unlock()
	go d.notifyLoop(conn)
	buf := make([]byte, 2048)
	for {
		_ = conn.SetReadDeadline(
			time.Now().Add(30 * time.Second))
		n, src, err := conn.ReadFromUDP(buf)
		if err != nil {
			select {
			case <-d.done:
				return
			default:
				continue
			}
		}
		req := string(buf[:n])
		if !strings.HasPrefix(req, "M-SEARCH") {
			continue
		}
		for _, resp := range d.ssdpResponses(req) {
			_, _ = conn.WriteToUDP([]byte(resp), src)
		}
	}
}

var ssdpTargets = []string{
	"upnp:rootdevice",
	"urn:schemas-upnp-org:device:MediaServer:1",
	"urn:schemas-upnp-org:service:ContentDirectory:1",
	"urn:schemas-upnp-org:service:ConnectionManager:1",
}

func (d *dlnaServer) ssdpResponses(req string) []string {
	st := ""
	for _, line := range strings.Split(req, "\r\n") {
		if strings.HasPrefix(strings.ToLower(line), "st:") {
			st = strings.TrimSpace(line[3:])
		}
	}
	var out []string
	for _, target := range ssdpTargets {
		if st != "ssdp:all" && st != target && st != d.udn {
			continue
		}
		usn := d.udn
		if target != "upnp:rootdevice" {
			usn += "::" + target
		}
		out = append(out, "HTTP/1.1 200 OK\r\n"+
			"CACHE-CONTROL: max-age=1800\r\n"+
			"EXT:\r\n"+
			"LOCATION: "+d.base+"/dlna/description.xml\r\n"+
			"SERVER: la.cast UPnP/1.0\r\n"+
			"ST: "+target+"\r\n"+
			"USN: "+usn+"\r\n\r\n")
	}
	return out
}

func (d *dlnaServer) notifyLoop(conn *net.UDPConn) {
	dst := &net.UDPAddr{
		IP: net.ParseIP("239.255.255.250"), Port: 1900}
	for {
		for _, target := range ssdpTargets {
			usn := d.udn
			if target != "upnp:rootdevice" {
				usn += "::" + target
			}
			msg := "NOTIFY * HTTP/1.1\r\n" +
				"HOST: 239.255.255.250:1900\r\n" +
				"CACHE-CONTROL: max-age=1800\r\n" +
				"LOCATION: " + d.base +
				"/dlna/description.xml\r\n" +
				"NT: " + target + "\r\n" +
				"NTS: ssdp:alive\r\n" +
				"SERVER: la.cast UPnP/1.0\r\n" +
				"USN: " + usn + "\r\n\r\n"
			_, _ = conn.WriteToUDP([]byte(msg), dst)
		}
		select {
		case <-d.done:
			return
		case <-time.After(60 * time.Second):
		}
	}
}

// tvbrowser-host: the TV Browser mod's browser. Chromium Embedded Framework (CEF) in off-screen mode: pages are drawn
// for the game, never into a window, and are a normal (not headless) Chromium. YouTube stops its videos in headless
// Chromium and in any Chromium under Wine, so under Proton the mod starts the Linux build of this program, outside Wine.
// On Windows this is a DLL, tvbrowser-host.dll: CEF's bootstrap.exe, renamed tvbrowser-host.exe, sets up Chromium's
// sandbox and then loads the DLL of its own name and calls RunWinMain.
//
// The mod drives the pages over the DevTools protocol as before, on the port it gives (--remote-debugging-port=N; not
// 0: Chromium then reports itself as automated, navigator.webdriver). Pages are made and closed through this program,
// one command a line on its control connection: 127.0.0.1:<port> of --tvb-control=<port>:<token>, which it connects
// to and greets with "hello <token>" (Wine gives a Linux program it starts no pipes, only /dev/null), or without that
// switch its standard input and output (Linux only):
//   new <key> <width> <height> <rate> <memory>   a page at about:blank#tvb=<key> (the mod finds its DevTools target by
//                                that address), drawn up to <rate> times a second into the shared memory <memory>
//   rate <key> <rate>
//   zoom <key> <percent>         the page lays out in width / zoom CSS pixels and is painted at that density: the
//                                picture stays width x height
//   mapped <key>                 the mod has the page's memory: its name can go (Linux: the file in /dev/shm)
//   close <key>
//   quit
// It answers on standard output: "ready", "made <key>", "closed <key>", and "popup <key> <address>" for a page that
// wanted a new window (none is made: the mod decides what its TV does). When the connection closes (the game quit or
// crashed), it closes every page and exits.
//
// A page's sound is not played here: CEF hands it to this program (CefAudioHandler), which passes it on for the game to
// play from the TV: "audio <key> <rate> <base64>" (16-bit stereo, little-endian, interleaved; about 20 ms a line), and
// "audioend <key>" when the page goes quiet.
//
// A page's pictures go into its shared memory as Chromium paints them, raw (BGRA, rows bottom up, as the game's textures
// are), with nothing encoded on the way. Linux: a file the mod names (in /dev/shm, which the game sees too under Proton);
// Windows: a named file mapping. Layout, 32-bit little-endian words (Pictures.cs reads it):
//   header (64 bytes): magic "TVB1", width, height, slots (3), latest slot, pictures so far
//   each slot: 16 bytes of header (its sequence number, odd while it is written), then width * height * 4 bytes
//
// Every other argument is Chromium's (--remote-debugging-port=..., --user-data-dir=..., ...).

#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <functional>
#include <map>
#include <memory>
#include <mutex>
#include <sstream>
#include <string>
#include <thread>
#include <vector>

#include "include/cef_app.h"
#include "include/cef_audio_handler.h"
#include "include/cef_browser.h"
#include "include/cef_client.h"
#include "include/cef_command_line.h"
#include "include/cef_life_span_handler.h"
#include "include/cef_render_handler.h"
#include "include/cef_task.h"

#if defined(_WIN32)
#include <winsock2.h>
#include "include/cef_sandbox_win.h"
#else
#include <arpa/inet.h>
#include <climits>
#include <csignal>
#include <cstdlib>
#include <cstring>
#include <fcntl.h>
#include <netinet/in.h>
#include <sys/mman.h>
#include <sys/socket.h>
#include <sys/stat.h>
#include <unistd.h>
#endif

namespace {

// --tvb-control's "<port>:<token>"
bool ControlSwitch(const std::string& v, int& port, std::string& token) {
  size_t colon = v.find(':');
  if (colon == std::string::npos) return false;
  // by hand: glibc 2.38's headers turn atoi and strtol into a C23 symbol older runtimes lack
  port = 0;
  for (size_t k = 0; k < colon && port <= 65535; k++) {
    if (v[k] < '0' || v[k] > '9') return false;
    port = port * 10 + (v[k] - '0');
  }
  token = v.substr(colon + 1);
  return port > 0 && port <= 65535;
}

#if defined(_WIN32)
// the control connection (the program has no console: there is always one)
SOCKET ctl = INVALID_SOCKET;

std::mutex out_lock;
void Say(const std::string& line) {
  std::lock_guard<std::mutex> g(out_lock);
  std::string s = line + "\n";
  for (size_t at = 0; at < s.size();) {
    int n = send(ctl, s.data() + at, static_cast<int>(s.size() - at), 0);
    if (n <= 0) return;
    at += n;
  }
}

// connects to the mod and greets it
bool Control(const std::string& v) {
  int port;
  std::string token;
  WSADATA wsa;
  if (!ControlSwitch(v, port, token) || WSAStartup(MAKEWORD(2, 2), &wsa) != 0) return false;
  ctl = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
  if (ctl == INVALID_SOCKET) return false;
  sockaddr_in a{};
  a.sin_family = AF_INET;
  a.sin_port = htons(static_cast<u_short>(port));
  a.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
  if (connect(ctl, reinterpret_cast<sockaddr*>(&a), sizeof a) != 0) return false;
  Say("hello " + token);
  return true;
}

// one line from the mod, without its line end (false once the connection closed)
bool ReadLine(std::string& line) {
  static std::string pending;
  while (true) {
    size_t nl = pending.find('\n');
    if (nl != std::string::npos) {
      line = pending.substr(0, nl);
      pending.erase(0, nl + 1);
      break;
    }
    char buf[1024];
    int n = recv(ctl, buf, sizeof buf, 0);
    if (n <= 0) {
      if (pending.empty()) return false;
      line.swap(pending);
      pending.clear();
      break;
    }
    pending.append(buf, n);
  }
  while (!line.empty() && line.back() == '\r') line.pop_back();
  return true;
}
#else
// the control connection (or standard input and output)
FILE* ctl_in = stdin;
FILE* ctl_out = stdout;

std::mutex out_lock;
void Say(const std::string& line) {
  std::lock_guard<std::mutex> g(out_lock);
  std::fwrite(line.data(), 1, line.size(), ctl_out);
  std::fputc('\n', ctl_out);
  std::fflush(ctl_out);
}

// --tvb-control=<port>:<token>: connects to the mod and greets it. False if the switch is there but it can't.
bool Control(int argc, char** argv) {
  const char* prefix = "--tvb-control=";
  for (int i = 1; i < argc; i++) {
    if (std::strncmp(argv[i], prefix, std::strlen(prefix)) != 0) continue;
    int port;
    std::string token;
    if (!ControlSwitch(argv[i] + std::strlen(prefix), port, token)) return false;
    int fd = socket(AF_INET, SOCK_STREAM, 0);
    if (fd < 0) return false;
    sockaddr_in a{};
    a.sin_family = AF_INET;
    a.sin_port = htons(static_cast<uint16_t>(port));
    a.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    if (connect(fd, reinterpret_cast<sockaddr*>(&a), sizeof a) != 0) return false;
    ctl_in = fdopen(fd, "r");
    ctl_out = fdopen(dup(fd), "w");
    if (!ctl_in || !ctl_out) return false;
    // a write after the mod went must not kill the program before it closes its pages
    std::signal(SIGPIPE, SIG_IGN);
    Say("hello " + token);
    return true;
  }
  return true;
}

// one line from the mod, without its line end (false at its end)
bool ReadLine(std::string& line) {
  line.clear();
  char buf[1024];
  while (std::fgets(buf, sizeof buf, ctl_in)) {
    line += buf;
    if (!line.empty() && line.back() == '\n') break;
  }
  if (line.empty()) return false;
  while (!line.empty() && (line.back() == '\n' || line.back() == '\r')) line.pop_back();
  return true;
}
#endif

// standard base64, for the sound's lines
std::string Base64(const unsigned char* p, size_t n) {
  static const char a[] = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
  std::string out;
  out.reserve((n + 2) / 3 * 4);
  for (size_t i = 0; i < n; i += 3) {
    unsigned v = p[i] << 16 | (i + 1 < n ? p[i + 1] << 8 : 0) | (i + 2 < n ? p[i + 2] : 0);
    out += a[v >> 18 & 63];
    out += a[v >> 12 & 63];
    out += i + 1 < n ? a[v >> 6 & 63] : '=';
    out += i + 2 < n ? a[v & 63] : '=';
  }
  return out;
}

class Fn : public CefTask {
 public:
  explicit Fn(std::function<void()> f) : f_(std::move(f)) {}
  void Execute() override { f_(); }
 private:
  std::function<void()> f_;
  IMPLEMENT_REFCOUNTING(Fn);
};
void OnUi(std::function<void()> f) { CefPostTask(TID_UI, new Fn(std::move(f))); }

// A page's shared memory (the layout above). UI thread only.
class Pictures {
 public:
  static const uint32_t kMagic = 0x31425654, kSlots = 3, kHeader = 64, kSlotHeader = 16;

  static std::unique_ptr<Pictures> Make(const std::string& name, int w, int h) {
    std::unique_ptr<Pictures> p(new Pictures(name, w, h));
    return p->Open() ? std::move(p) : nullptr;
  }
  ~Pictures() {
#if defined(_WIN32)
    if (at_) UnmapViewOfFile(at_);
    if (map_) CloseHandle(map_);
#else
    if (at_) munmap(at_, size_);
    Forget();
#endif
  }
  // the name goes, the memory stays for those who have it (Windows: it goes with its last handle anyway)
  void Forget() {
#if !defined(_WIN32)
    if (named_) unlink(name_.c_str());
    named_ = false;
#endif
  }
  // one picture: the view, and an open drop-down list over it (its own bitmap, at x, y from the view's top left)
  void Publish(const std::vector<unsigned char>& view, const std::vector<unsigned char>* popup, int x, int y, int pw, int ph) {
    uint32_t n = ++count_, slot = n % kSlots;
    unsigned char* s = at_ + kHeader + slot * (kSlotHeader + Bytes());
    Word(s, 2 * n - 1);
    std::atomic_thread_fence(std::memory_order_seq_cst);
    unsigned char* pixels = s + kSlotHeader;
    size_t row = static_cast<size_t>(w_) * 4;
    for (int r = 0; r < h_; r++) std::memcpy(pixels + (h_ - 1 - r) * row, view.data() + r * row, row);
    if (popup) {
      int from = std::max(0, -x), to = std::min(pw, w_ - x);
      for (int r = std::max(0, -y); r < ph && y + r < h_; r++)
        if (to > from)
          std::memcpy(pixels + (h_ - 1 - (y + r)) * row + (x + from) * 4, popup->data() + (static_cast<size_t>(r) * pw + from) * 4,
                      static_cast<size_t>(to - from) * 4);
    }
    std::atomic_thread_fence(std::memory_order_seq_cst);
    Word(s, 2 * n);
    Word(at_ + 16, slot);
    std::atomic_thread_fence(std::memory_order_seq_cst);
    Word(at_ + 20, n);
  }

 private:
  Pictures(std::string name, int w, int h) : name_(std::move(name)), w_(w), h_(h) {
    size_ = kHeader + kSlots * (kSlotHeader + Bytes());
  }
  size_t Bytes() const { return static_cast<size_t>(w_) * h_ * 4; }
  static void Word(unsigned char* p, uint32_t v) { *reinterpret_cast<volatile uint32_t*>(p) = v; }
  bool Open() {
#if defined(_WIN32)
    map_ = CreateFileMappingA(INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, static_cast<DWORD>(size_), name_.c_str());
    if (!map_ || GetLastError() == ERROR_ALREADY_EXISTS) return false;
    at_ = static_cast<unsigned char*>(MapViewOfFile(map_, FILE_MAP_ALL_ACCESS, 0, 0, size_));
    if (!at_) return false;
#else
    int fd = open(name_.c_str(), O_CREAT | O_EXCL | O_RDWR, 0600);
    if (fd < 0) return false;
    named_ = true;
    // all of it reserved now: a full /dev/shm fails here, not with a signal at the first write
    if (posix_fallocate(fd, 0, static_cast<off_t>(size_)) != 0) { close(fd); return false; }
    void* m = mmap(nullptr, size_, PROT_READ | PROT_WRITE, MAP_SHARED, fd, 0);
    close(fd);
    if (m == MAP_FAILED) return false;
    at_ = static_cast<unsigned char*>(m);
#endif
    Word(at_ + 4, w_);
    Word(at_ + 8, h_);
    Word(at_ + 12, kSlots);
    std::atomic_thread_fence(std::memory_order_seq_cst);
    Word(at_, kMagic);
    return true;
  }
  std::string name_;
  int w_, h_;
  size_t size_ = 0;
  unsigned char* at_ = nullptr;
  uint32_t count_ = 0;
#if defined(_WIN32)
  HANDLE map_ = nullptr;
#else
  bool named_ = false;
#endif
};

class Page;
std::map<std::string, CefRefPtr<CefBrowser>> pages;   // UI thread only
bool quitting = false;

void QuitIfDone() {
  if (quitting && pages.empty()) CefQuitMessageLoop();
}

class Page : public CefClient, public CefRenderHandler, public CefLifeSpanHandler, public CefAudioHandler {
 public:
  Page(std::string key, int w, int h, std::unique_ptr<Pictures> pictures)
      : key_(std::move(key)), w_(w), h_(h), pictures_(std::move(pictures)), view_(static_cast<size_t>(w) * h * 4, 255) {}
  void Mapped() { if (pictures_) pictures_->Forget(); }
  void Zoom(CefRefPtr<CefBrowser> browser, int percent) {
    float z = percent / 100.f;
    if (z == zoom_) return;
    zoom_ = z;
    browser->GetHost()->NotifyScreenInfoChanged();
    browser->GetHost()->WasResized();
    browser->GetHost()->Invalidate(PET_VIEW);
  }
  CefRefPtr<CefRenderHandler> GetRenderHandler() override { return this; }
  CefRefPtr<CefLifeSpanHandler> GetLifeSpanHandler() override { return this; }
  CefRefPtr<CefAudioHandler> GetAudioHandler() override { return this; }

  // the page's sound, for the game
  bool GetAudioParameters(CefRefPtr<CefBrowser>, CefAudioParameters& params) override {
    params.channel_layout = CEF_CHANNEL_LAYOUT_STEREO;
    params.sample_rate = 48000;
    return true;
  }
  void OnAudioStreamStarted(CefRefPtr<CefBrowser>, const CefAudioParameters& params, int channels) override {
    channels_ = channels;
    rate_ = params.sample_rate;
  }
  void OnAudioStreamPacket(CefRefPtr<CefBrowser>, const float** data, int frames, int64_t) override {
    int ch = channels_;
    if (ch < 1 || frames <= 0) return;
    pcm_.resize(static_cast<size_t>(frames) * 4);
    for (int i = 0; i < frames; i++)
      for (int c = 0; c < 2; c++) {
        float f = data[c < ch ? c : 0][i];
        int v = static_cast<int>((f > 1.f ? 1.f : f < -1.f ? -1.f : f) * 32767.f);
        pcm_[i * 4 + c * 2] = static_cast<unsigned char>(v & 255);
        pcm_[i * 4 + c * 2 + 1] = static_cast<unsigned char>(v >> 8 & 255);
      }
    Say("audio " + key_ + " " + std::to_string(rate_) + " " + Base64(pcm_.data(), pcm_.size()));
  }
  void OnAudioStreamStopped(CefRefPtr<CefBrowser>) override { Say("audioend " + key_); }
  void OnAudioStreamError(CefRefPtr<CefBrowser>, const CefString&) override { Say("audioend " + key_); }

  // the page's size in CSS pixels, and how many picture pixels one is
  void GetViewRect(CefRefPtr<CefBrowser>, CefRect& rect) override {
    rect = CefRect(0, 0, static_cast<int>(std::lround(w_ / zoom_)), static_cast<int>(std::lround(h_ / zoom_)));
  }
  bool GetScreenInfo(CefRefPtr<CefBrowser> browser, CefScreenInfo& info) override {
    CefRect view;
    GetViewRect(browser, view);
    info.device_scale_factor = zoom_;
    info.depth = 24;
    info.depth_per_component = 8;
    info.rect = info.available_rect = view;
    return true;
  }
  // the page as Chromium painted it, into the shared memory (a drop-down list comes as a picture of its own)
  void OnPaint(CefRefPtr<CefBrowser>, PaintElementType type, const RectList&, const void* buffer, int width, int height) override {
    if (!pictures_ || width <= 0 || height <= 0) return;
    const unsigned char* from = static_cast<const unsigned char*>(buffer);
    if (type == PET_POPUP) {
      popup_.assign(from, from + static_cast<size_t>(width) * height * 4);
      popup_w_ = width;
      popup_h_ = height;
    } else {
      size_t row = static_cast<size_t>(w_) * 4, in = static_cast<size_t>(width) * 4;
      for (int r = 0; r < h_ && r < height; r++) std::memcpy(view_.data() + r * row, from + r * in, std::min(row, in));
    }
    Publish();
  }
  void OnPopupShow(CefRefPtr<CefBrowser> browser, bool show) override {
    popup_shown_ = show;
    if (!show) {
      popup_.clear();
      Publish();
      browser->GetHost()->Invalidate(PET_VIEW);
    }
  }
  void OnPopupSize(CefRefPtr<CefBrowser>, const CefRect& rect) override { popup_at_ = rect; }

  // a popup (target=_blank, window.open): never a window of its own, the mod is told
  bool OnBeforePopup(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame>, int, const CefString& target_url,
                     const CefString&, WindowOpenDisposition, bool, const CefPopupFeatures&, CefWindowInfo&,
                     CefRefPtr<CefClient>&, CefBrowserSettings&, CefRefPtr<CefDictionaryValue>&, bool*) override {
    std::string url = target_url.ToString();
    if (!url.empty() && url.find_first_of(" \r\n") == std::string::npos) Say("popup " + key_ + " " + url);
    return true;
  }
  void OnAfterCreated(CefRefPtr<CefBrowser> browser) override {
    // its sound only goes to the game (the audio handler still gets it); not --mute-audio, which silences that too
    browser->GetHost()->SetAudioMuted(true);
    pages[key_] = browser;
    Say("made " + key_);
  }
  void OnBeforeClose(CefRefPtr<CefBrowser>) override {
    pictures_.reset();
    pages.erase(key_);
    Say("closed " + key_);
    QuitIfDone();
  }

 private:
  void Publish() {
    if (!pictures_) return;
    bool popup = popup_shown_ && !popup_.empty();
    pictures_->Publish(view_, popup ? &popup_ : nullptr, static_cast<int>(std::lround(popup_at_.x * zoom_)),
                       static_cast<int>(std::lround(popup_at_.y * zoom_)), popup_w_, popup_h_);
  }
  std::string key_;
  int w_, h_;
  std::unique_ptr<Pictures> pictures_;
  std::vector<unsigned char> view_, popup_;   // top row first, as CEF gives them
  bool popup_shown_ = false;
  CefRect popup_at_;                          // in the page's CSS pixels
  int popup_w_ = 0, popup_h_ = 0;
  float zoom_ = 1.f;
  int channels_ = 0, rate_ = 48000;   // the sound's (set before its packets)
  std::vector<unsigned char> pcm_;    // CEF's audio thread only
  IMPLEMENT_REFCOUNTING(Page);
};

void Command(const std::string& line) {
  std::istringstream in(line);
  std::string verb, key;
  in >> verb >> key;
  if (verb == "new") {
    int w = 0, h = 0, rate = 30;
    std::string memory;
    in >> w >> h >> rate >> std::ws;
    std::getline(in, memory);
    if (key.empty() || pages.count(key) || w < 16 || h < 16 || w > 4096 || h > 4096 || memory.empty()) { Say("error new " + key); return; }
    std::unique_ptr<Pictures> pictures = Pictures::Make(memory, w, h);
    if (!pictures) { Say("error memory " + key); return; }
    CefWindowInfo wi;
    wi.SetAsWindowless(kNullWindowHandle);
    CefBrowserSettings bs;
    bs.windowless_frame_rate = rate < 1 ? 1 : rate > 60 ? 60 : rate;
    bs.background_color = CefColorSetARGB(255, 255, 255, 255);
    CefBrowserHost::CreateBrowser(wi, new Page(key, w, h, std::move(pictures)), "about:blank#tvb=" + key, bs, nullptr, nullptr);
  } else if (verb == "rate") {
    int rate = 30;
    in >> rate;
    auto it = pages.find(key);
    if (it != pages.end()) it->second->GetHost()->SetWindowlessFrameRate(rate < 1 ? 1 : rate > 60 ? 60 : rate);
  } else if (verb == "zoom") {
    int percent = 100;
    in >> percent;
    auto it = pages.find(key);
    if (it != pages.end() && percent >= 25 && percent <= 500)
      static_cast<Page*>(it->second->GetHost()->GetClient().get())->Zoom(it->second, percent);
  } else if (verb == "mapped") {
    auto it = pages.find(key);
    if (it != pages.end()) static_cast<Page*>(it->second->GetHost()->GetClient().get())->Mapped();
  } else if (verb == "close") {
    auto it = pages.find(key);
    if (it != pages.end()) { CefRefPtr<CefBrowser> b = it->second; b->GetHost()->CloseBrowser(true); }
  } else if (verb == "quit") {
    if (quitting) return;
    quitting = true;
    // a copy: closing can call OnBeforeClose at once, which takes the page out of the map
    std::vector<CefRefPtr<CefBrowser>> all;
    for (auto& p : pages) all.push_back(p.second);
    for (auto& b : all) b->GetHost()->CloseBrowser(true);
    QuitIfDone();
    // a page that doesn't close in 5 s doesn't keep the program alive
    CefPostDelayedTask(TID_UI, new Fn([] { CefQuitMessageLoop(); }), 5000);
  } else if (!verb.empty()) {
    Say("error " + verb);
  }
}

class App : public CefApp, public CefBrowserProcessHandler {
 public:
  CefRefPtr<CefBrowserProcessHandler> GetBrowserProcessHandler() override { return this; }
  void OnContextInitialized() override {
    Say("ready");
    std::thread([] {
      std::string line;
      while (ReadLine(line)) OnUi([line] { Command(line); });
      OnUi([] { Command("quit"); });
    }).detach();
  }
  IMPLEMENT_REFCOUNTING(App);
};

}  // namespace

#if defined(_WIN32)
// bootstrap.exe's call, with the sandbox it made
int RunWinMain(HINSTANCE instance, LPWSTR, int, void* sandbox, cef_version_info_t*) {
  CefMainArgs args(instance);
#else
int main(int argc, char** argv) {
  CefMainArgs args(argc, argv);
  void* sandbox = nullptr;
  // Under Proton the mod starts this program through the dynamic loader (ld-linux runs a file without its execute
  // bit, which a file written by a Windows program doesn't have). Chromium starts its helper processes from this file
  // itself, so it is made executable here, and named as their program below.
  static char self[PATH_MAX];
  if (!realpath(argv[0], self)) self[0] = 0;
  if (self[0] && access(self, X_OK) != 0) chmod(self, 0755);
#endif
  // the same program is every one of Chromium's helper processes (renderer, GPU, network)
  int code = CefExecuteProcess(args, nullptr, sandbox);
  if (code >= 0) return code;
  CefRefPtr<CefCommandLine> cl = CefCommandLine::CreateCommandLine();
#if defined(_WIN32)
  cl->InitFromString(::GetCommandLineW());
  if (!Control(cl->GetSwitchValue("tvb-control"))) return 2;
#else
  cl->InitFromArgv(argc, argv);
  if (!Control(argc, argv)) return 2;
#endif

  CefSettings settings;
  settings.windowless_rendering_enabled = true;
  // Linux: no sandbox (Chromium's needs user namespaces or a setuid helper, neither certain inside Steam's runtime)
  settings.no_sandbox = sandbox == nullptr;
  settings.log_severity = LOGSEVERITY_ERROR;
#if !defined(_WIN32)
  if (self[0]) CefString(&settings.browser_subprocess_path) = std::string(self);
#endif
  // the profile: cookies and cache live where the mod says (a temporary folder it deletes)
  std::string profile = cl->GetSwitchValue("user-data-dir");
  if (!profile.empty()) {
    CefString(&settings.root_cache_path) = profile;
    CefString(&settings.cache_path) = profile;
  }
  if (!CefInitialize(args, settings, new App(), sandbox)) return 1;
  CefRunMessageLoop();
  CefShutdown();
  // not a normal return: the standard-input thread is still blocked reading, and exit's clean-up would run under it
  std::fflush(stdout);
  std::_Exit(0);
}

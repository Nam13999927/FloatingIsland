// FloatingIsland.BatteryHelper — headless GPL-3.0 NDJSON battery polling helper.
// Wraps the GUI-free polling core from krisgfx9/Wireless-Device-Battery-Monitor.
#include <windows.h>
#include <dbt.h>

#include <atomic>
#include <chrono>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <map>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

#include "battery_state.h"
#include "custom_drivers.h"
#include "devices.h"
#include "device_prefs.h"
#include "drivers/event_decoders.h"
#include "hid_listener.h"
#include "platform_compat.h"
#include "power_json.h"
#include "status_json.h"

namespace {

constexpr std::uint64_t kPollIntervalMs = 30000;
constexpr std::uint64_t kDeviceChangeDebounceMs = 1500;
constexpr UINT kMsgQuit = WM_APP + 2;

void WriteStdoutUtf8(const std::string& data) {
    static std::mutex s_stdoutGate;
    std::lock_guard<std::mutex> lock(s_stdoutGate);
    HANDLE hOut = GetStdHandle(STD_OUTPUT_HANDLE);
    if (hOut == INVALID_HANDLE_VALUE || hOut == nullptr)
        return;

    const char* ptr = data.data();
    size_t remaining = data.size();
    while (remaining > 0) {
        DWORD chunk = remaining > 65536 ? 65536 : static_cast<DWORD>(remaining);
        DWORD written = 0;
        if (!WriteFile(hOut, ptr, chunk, &written, nullptr) || written == 0)
            break;
        ptr += written;
        remaining -= written;
    }
}

std::string EscapeJsonString(const std::string& s) {
    std::string out;
    out.reserve(s.size() + 8);
    for (unsigned char c : s) {
        switch (c) {
            case '"':  out += "\\\""; break;
            case '\\': out += "\\\\"; break;
            case '\b': out += "\\b"; break;
            case '\f': out += "\\f"; break;
            case '\n': out += "\\n"; break;
            case '\r': out += "\\r"; break;
            case '\t': out += "\\t"; break;
            default:
                if (c < 0x20) {
                    char buf[8];
                    std::snprintf(buf, sizeof(buf), "\\u%04x", c);
                    out += buf;
                } else {
                    out.push_back(static_cast<char>(c));
                }
        }
    }
    return out;
}

std::string QuoteWide(const std::wstring& w) {
    return "\"" + EscapeJsonString(WideToUtf8(w)) + "\"";
}

const char* BoolStr(bool v) { return v ? "true" : "false"; }

std::string UtcNowIso() {
    SYSTEMTIME st{};
    GetSystemTime(&st);
    char buf[32];
    std::snprintf(buf, sizeof(buf), "%04u-%02u-%02uT%02u:%02u:%02uZ",
                  st.wYear, st.wMonth, st.wDay, st.wHour, st.wMinute, st.wSecond);
    return buf;
}

struct SerializedDevice {
    std::wstring key;
    std::wstring name;
    std::wstring via;
    DeviceKind kind = DeviceKind::Other;
    int percent = -1;
    bool live = false;
    bool dim = false;
    bool charging = false;
    bool chargeKnown = false;
    bool full = false;
    bool asleep = false;
    bool connected = true;
    std::wstring detail;
    std::wstring levelText;
    std::string state;
    std::string reason;
    std::string lastReadingAt;
    bool hasAge = false;
    std::uint64_t readingAgeSeconds = 0;
    std::vector<BatteryComponent> batteries;
};

std::string BuildCompactLineJson(const std::vector<SerializedDevice>& devices, const std::string& updatedUtc) {
    std::string out;
    out.reserve(512 + devices.size() * 256);
    out += "{\"version\":1,\"updated\":\"";
    out += EscapeJsonString(updatedUtc);
    out += "\",\"devices\":[";

    for (size_t i = 0; i < devices.size(); i++) {
        const auto& d = devices[i];
        if (i > 0) out.push_back(',');
        out += "{\"key\":";
        out += QuoteWide(d.key);
        out += ",\"name\":";
        out += QuoteWide(d.name);
        out += ",\"kind\":\"";
        out += KindId(d.kind);
        out += "\",\"via\":";
        out += QuoteWide(d.via);
        out += ",\"percent\":";
        out += std::to_string(d.percent);
        out += ",\"live\":";
        out += BoolStr(d.live);
        out += ",\"dim\":";
        out += BoolStr(d.dim);
        out += ",\"charging\":";
        out += BoolStr(d.charging);
        out += ",\"chargeKnown\":";
        out += BoolStr(d.chargeKnown);
        out += ",\"full\":";
        out += BoolStr(d.full);
        out += ",\"asleep\":";
        out += BoolStr(d.asleep);
        out += ",\"connected\":";
        out += BoolStr(d.connected);
        out += ",\"detail\":";
        out += QuoteWide(d.detail);
        out += ",\"levelText\":";
        out += QuoteWide(d.levelText);
        out += ",\"state\":\"";
        out += EscapeJsonString(d.state);
        out += "\",\"reason\":\"";
        out += EscapeJsonString(d.reason);
        out += "\",\"last_reading_at\":";
        if (d.lastReadingAt.empty()) {
            out += "null";
        } else {
            out.push_back('"');
            out += EscapeJsonString(d.lastReadingAt);
            out.push_back('"');
        }
        out += ",\"reading_age_seconds\":";
        out += d.hasAge ? std::to_string(d.readingAgeSeconds) : "null";
        out += ",\"batteries\":[";
        for (size_t j = 0; j < d.batteries.size(); j++) {
            const auto& b = d.batteries[j];
            if (j > 0) out.push_back(',');
            out += "{\"name\":";
            out += QuoteWide(b.name);
            out += ",\"percent\":";
            out += std::to_string(b.percent);
            out += ",\"charging\":";
            out += BoolStr(b.charging);
            out += ",\"full\":";
            out += BoolStr(b.full);
            out.push_back('}');
        }
        out += "]}";
    }

    out += "]}\n";
    return out;
}

class PollEngine {
public:
    PollEngine() { customEngine_.Reload(); }

    void SetCustomDriversDir(const std::wstring& dir) {
        customEngine_.SetDirectory(dir);
        customEngine_.Reload();
    }

    void ReloadCustomDrivers() { customEngine_.Reload(); }
    void ResetCustomBackoff() { customEngine_.ResetBackoff(); }

    std::string PollOnceLine() {
        const std::uint64_t nowTick = GetTickCount64();
        const std::string nowUtc = UtcNowIso();
        DevicePollSnapshot snapshot = PollDevicesSnapshot();

        if (customEngine_.HasEnabledDrivers()) {
            auto colls = EnumHid();
            customEngine_.ApplyToSnapshot(snapshot, colls, nowTick, nowUtc);
        }

        std::vector<SerializedDevice> output;
        output.reserve(snapshot.devices.size());

        std::map<std::wstring, bool> seenKeys;
        for (auto& d : snapshot.devices) {
            if (d.key.empty())
                continue;
            seenKeys[d.key] = true;

            if (d.reportUtc.empty() && battery_state::Confirmed(d)) {
                d.reportUtc = nowUtc;
                if (d.reportTick == 0)
                    d.reportTick = nowTick;
            }

            auto& reading = readings_[d.key];
            battery_state::Observe(reading, d, nowTick);
            battery_state::View view = battery_state::Resolve(d, reading, nowTick, kPollIntervalMs, /*dimHistorical=*/true);

            SerializedDevice s;
            s.key = d.key;
            s.name = d.name;
            s.via = d.via;
            s.kind = d.kind;
            s.percent = view.percent;
            s.live = view.live;
            s.dim = view.dim;
            s.charging = view.charging;
            s.chargeKnown = d.batteryBand == BatteryBand::Unreported ? view.live : d.chargeKnown;
            s.full = view.full;
            s.asleep = view.asleep;
            s.connected = d.connected;
            s.detail = d.detail;
            s.levelText = d.levelText;
            s.state = battery_state::StateId(view.state);
            s.reason = battery_state::ReasonId(view.reason);
            s.lastReadingAt = view.readingUtc;
            if (view.readingTick > 0 && nowTick >= view.readingTick) {
                s.hasAge = true;
                s.readingAgeSeconds = (nowTick - view.readingTick) / 1000ULL;
            }
            s.batteries = d.batteries;
            output.push_back(std::move(s));
        }

        // Prune readings whose transport was explicitly removed from a complete inventory.
        for (auto it = readings_.begin(); it != readings_.end();) {
            if (!seenKeys.count(it->first) && battery_state::Removed(it->second, snapshot))
                it = readings_.erase(it);
            else
                ++it;
        }

        return BuildCompactLineJson(output, nowUtc);
    }

private:
    std::map<std::wstring, battery_state::Reading> readings_;
    custom_drivers::CustomDriverEngine customEngine_;
};

struct StreamState {
    std::atomic<bool> stop{false};
    std::atomic<bool> reloadRequested{false};
    std::atomic<bool> resetBackoffRequested{false};
    std::atomic<std::uint64_t> pausedUntilTick{0};
    std::wstring customDriversDir;
    std::mutex pollMutex;
    bool pollRequested = true;
    std::uint64_t earliestPollTick = 0;
    std::mutex handleMutex;
    HANDLE wakeEvent = nullptr;
    HWND hwnd = nullptr;
    HidEventListener* listener = nullptr;
};

StreamState* g_streamState = nullptr;

void SignalWake(StreamState& state) {
    std::lock_guard<std::mutex> lock(state.handleMutex);
    if (state.wakeEvent)
        SetEvent(state.wakeEvent);
}

void PostQuitToWindow(StreamState& state) {
    std::lock_guard<std::mutex> lock(state.handleMutex);
    if (state.hwnd)
        PostMessageW(state.hwnd, kMsgQuit, 0, 0);
}

void RequestPollAfter(StreamState& state, std::uint32_t delayMs) {
    const std::uint64_t target = GetTickCount64() + delayMs;
    {
        std::lock_guard<std::mutex> lock(state.pollMutex);
        if (!state.pollRequested || target < state.earliestPollTick)
            state.earliestPollTick = target;
        state.pollRequested = true;
    }
    SignalWake(state);
}

class RefreshSink final : public IRefreshSink {
public:
    explicit RefreshSink(std::shared_ptr<StreamState> state) : state_(std::move(state)) {}

    void RequestRefresh(std::uint32_t delayMs) override {
        RequestPollAfter(*state_, delayMs);
    }

private:
    std::shared_ptr<StreamState> state_;
};

LRESULT CALLBACK HiddenWndProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam) {
    if (msg == WM_DEVICECHANGE && g_streamState) {
        if (wParam == DBT_DEVICEARRIVAL ||
            wParam == DBT_DEVICEREMOVECOMPLETE ||
            wParam == DBT_DEVNODES_CHANGED) {
            if (g_streamState->listener)
                g_streamState->listener->DevicesChanged();
            g_streamState->resetBackoffRequested.store(true);
            RequestPollAfter(*g_streamState, static_cast<std::uint32_t>(kDeviceChangeDebounceMs));
        }
        return TRUE;
    }
    if (msg == kMsgQuit) {
        PostQuitMessage(0);
        return 0;
    }
    return DefWindowProcW(hwnd, msg, wParam, lParam);
}

void RunStdinReader(std::shared_ptr<StreamState> state) {
    HANDLE hIn = GetStdHandle(STD_INPUT_HANDLE);
    if (hIn == INVALID_HANDLE_VALUE || hIn == nullptr)
        return;

    std::string pending;
    char buf[256];
    while (!state->stop.load()) {
        DWORD readBytes = 0;
        if (!ReadFile(hIn, buf, sizeof(buf), &readBytes, nullptr) || readBytes == 0) {
            // EOF / parent closed pipe -> clean shutdown.
            state->stop.store(true);
            SignalWake(*state);
            PostQuitToWindow(*state);
            break;
        }
        pending.append(buf, buf + readBytes);
        size_t pos = 0;
        while ((pos = pending.find('\n')) != std::string::npos) {
            std::string line = pending.substr(0, pos);
            pending.erase(0, pos + 1);
            while (!line.empty() && (line.back() == '\r' || line.back() == ' ' || line.back() == '\t'))
                line.pop_back();
            if (line == "refresh") {
                RequestPollAfter(*state, 0);
            } else if (line == "reload") {
                state->reloadRequested.store(true);
                RequestPollAfter(*state, 0);
            } else if (line == "pause") {
                state->pausedUntilTick.store(GetTickCount64() + 12000ULL);
            } else if (line == "resume") {
                state->pausedUntilTick.store(0);
                SignalWake(*state);
            } else if (line == "quit") {
                state->stop.store(true);
                SignalWake(*state);
                PostQuitToWindow(*state);
                return;
            }
        }
    }
}

int RunStreamMode(const std::wstring& customDriversDir) {
    auto state = std::make_shared<StreamState>();
    state->customDriversDir = customDriversDir;
    state->wakeEvent = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    g_streamState = state.get();

    WNDCLASSW wc{};
    wc.lpfnWndProc = HiddenWndProc;
    wc.hInstance = GetModuleHandleW(nullptr);
    wc.lpszClassName = L"FloatingIslandBatteryHelperMsgWnd";
    RegisterClassW(&wc);

    state->hwnd = CreateWindowExW(
        0, wc.lpszClassName, L"", 0,
        0, 0, 0, 0,
        HWND_MESSAGE, nullptr, wc.hInstance, nullptr);

    HDEVNOTIFY hDevNotify = nullptr;
    if (state->hwnd) {
        DEV_BROADCAST_DEVICEINTERFACE_W filter{};
        filter.dbcc_size = sizeof(filter);
        filter.dbcc_devicetype = DBT_DEVTYP_DEVICEINTERFACE;
        hDevNotify = RegisterDeviceNotificationW(
            state->hwnd,
            &filter,
            DEVICE_NOTIFY_WINDOW_HANDLE | DEVICE_NOTIFY_ALL_INTERFACE_CLASSES);
    }

    RefreshSink sink(state);
    HidEventListener listener(HidEventDecoders());
    state->listener = &listener;
    listener.Start(sink);

    std::thread pollThread([state]() {
        const HRESULT comHr = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
        PollEngine engine;
        if (!state->customDriversDir.empty())
            engine.SetCustomDriversDir(state->customDriversDir);
        std::uint64_t nextPeriodicTick = GetTickCount64();
        while (!state->stop.load()) {
            if (state->reloadRequested.exchange(false))
                engine.ReloadCustomDrivers();
            if (state->resetBackoffRequested.exchange(false))
                engine.ResetCustomBackoff();

            const std::uint64_t now = GetTickCount64();
            const std::uint64_t pausedUntil = state->pausedUntilTick.load();
            if (pausedUntil > now) {
                const std::uint64_t diff = pausedUntil - now;
                DWORD sleepMs = diff > 250 ? 250 : static_cast<DWORD>(diff);
                HANDLE ev = nullptr;
                {
                    std::lock_guard<std::mutex> lock(state->handleMutex);
                    ev = state->wakeEvent;
                }
                if (ev) WaitForSingleObject(ev, sleepMs);
                else Sleep(sleepMs);
                continue;
            }
            if (pausedUntil != 0)
                state->pausedUntilTick.store(0);

            bool doPoll = false;
            DWORD waitMs = 1000;

            {
                std::lock_guard<std::mutex> lock(state->pollMutex);
                if (state->pollRequested) {
                    if (now >= state->earliestPollTick) {
                        state->pollRequested = false;
                        doPoll = true;
                    } else {
                        const std::uint64_t diff = state->earliestPollTick - now;
                        waitMs = diff > 1000 ? 1000 : static_cast<DWORD>(diff);
                    }
                } else if (now >= nextPeriodicTick) {
                    doPoll = true;
                } else {
                    const std::uint64_t diff = nextPeriodicTick - now;
                    waitMs = diff > 1000 ? 1000 : static_cast<DWORD>(diff);
                }
            }

            if (doPoll) {
                if (state->pausedUntilTick.load() > GetTickCount64())
                    continue;
                const std::string line = engine.PollOnceLine();
                WriteStdoutUtf8(line);
                nextPeriodicTick = GetTickCount64() + kPollIntervalMs;
                continue;
            }

            HANDLE ev = nullptr;
            {
                std::lock_guard<std::mutex> lock(state->handleMutex);
                ev = state->wakeEvent;
            }
            if (ev)
                WaitForSingleObject(ev, waitMs);
            else
                Sleep(waitMs);
        }
        if (SUCCEEDED(comHr))
            CoUninitialize();
    });

    std::thread stdinThread([state]() { RunStdinReader(state); });
    stdinThread.detach();

    MSG msg{};
    while (!state->stop.load() && GetMessageW(&msg, nullptr, 0, 0) > 0) {
        TranslateMessage(&msg);
        DispatchMessageW(&msg);
    }

    state->stop.store(true);
    SignalWake(*state);
    if (pollThread.joinable())
        pollThread.join();

    state->listener = nullptr;
    listener.Stop();
    ShutdownDevices();

    HWND hwndToDestroy = nullptr;
    HANDLE evToClose = nullptr;
    {
        std::lock_guard<std::mutex> lock(state->handleMutex);
        hwndToDestroy = state->hwnd;
        state->hwnd = nullptr;
        evToClose = state->wakeEvent;
        state->wakeEvent = nullptr;
    }
    if (hDevNotify)
        UnregisterDeviceNotification(hDevNotify);
    if (hwndToDestroy)
        DestroyWindow(hwndToDestroy);
    if (evToClose)
        CloseHandle(evToClose);
    g_streamState = nullptr;
    return 0;
}

}  // namespace

int wmain(int argc, wchar_t** argv) {
    const HRESULT comHr = CoInitializeEx(nullptr, COINIT_MULTITHREADED);

    bool once = false;
    bool dumpHid = false;
    bool selfTest = false;
    std::wstring customDriversDir;
    std::wstring testDriverPath;
    for (int i = 1; i < argc; i++) {
        if (std::wcscmp(argv[i], L"--once") == 0)
            once = true;
        else if (std::wcscmp(argv[i], L"--dump-hid") == 0)
            dumpHid = true;
        else if (std::wcscmp(argv[i], L"--self-test") == 0)
            selfTest = true;
        else if (std::wcscmp(argv[i], L"--custom-drivers-dir") == 0 && i + 1 < argc)
            customDriversDir = argv[++i];
        else if (std::wcscmp(argv[i], L"--test-driver") == 0 && i + 1 < argc)
            testDriverPath = argv[++i];
    }

    int exitCode = 0;
    if (selfTest) {
        WriteStdoutUtf8(custom_drivers::RunSelfTestJson());
    } else if (!testDriverPath.empty()) {
        custom_drivers::CustomDriverEngine engine;
        WriteStdoutUtf8(engine.TestSingleFileJson(testDriverPath));
        ShutdownDevices();
    } else if (dumpHid) {
        WriteStdoutUtf8(WideToUtf8(DumpHidCollections()));
    } else if (once) {
        PollEngine engine;
        if (!customDriversDir.empty())
            engine.SetCustomDriversDir(customDriversDir);
        WriteStdoutUtf8(engine.PollOnceLine());
        ShutdownDevices();
    } else {
        exitCode = RunStreamMode(customDriversDir);
    }

    if (SUCCEEDED(comHr))
        CoUninitialize();
    return exitCode;
}

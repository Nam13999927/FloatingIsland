// Custom HID JSON driver engine for FloatingIsland.BatteryHelper.
// Runs strictly outside upstream/ so vendored driver sources stay untouched.
#include "custom_drivers.h"

#include <windows.h>

#include <algorithm>
#include <cctype>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <cwctype>
#include <map>
#include <memory>
#include <set>
#include <sstream>
#include <string>
#include <vector>

#include "drivers/autodetect_policy.h"
#include "drivers/family_readers.h"
#include "platform_compat.h"

namespace custom_drivers {

constexpr size_t kMaxFileBytes = 64 * 1024;
constexpr size_t kMaxDriverFiles = 64;
constexpr int kMaxJsonDepth = 16;
constexpr size_t kMaxRequestBytes = 128;
constexpr int kFailureBackoffThreshold = 3;
constexpr std::uint64_t kBackoffIntervalMs = 120ULL * 1000ULL;
constexpr std::uint64_t kLastKnownGraceMs = 1800ULL * 1000ULL;

struct JsonValue {
    enum class Type { Null, Bool, Int, Double, String, Array, Object };
    Type type = Type::Null;
    bool boolVal = false;
    std::int64_t intVal = 0;
    double doubleVal = 0.0;
    std::string strVal;
    std::vector<JsonValue> arrVal;
    std::map<std::string, JsonValue> objVal;

    const JsonValue* Get(const char* key) const {
        if (type != Type::Object) return nullptr;
        auto it = objVal.find(key);
        return it == objVal.end() ? nullptr : &it->second;
    }
};

class JsonParser {
public:
    explicit JsonParser(const std::string& input) : s_(input) {}

    bool Parse(JsonValue& out, std::string& error) {
        if (s_.size() > kMaxFileBytes) {
            error = "File vượt quá giới hạn 64 KB.";
            return false;
        }
        SkipWs();
        if (!ParseValue(out, 0, error)) return false;
        SkipWs();
        if (pos_ != s_.size()) {
            error = "Dữ liệu thừa sau cuối JSON.";
            return false;
        }
        return true;
    }

private:
    void SkipWs() {
        while (pos_ < s_.size()) {
            unsigned char c = static_cast<unsigned char>(s_[pos_]);
            if (c == ' ' || c == '\t' || c == '\r' || c == '\n') {
                ++pos_;
            } else {
                break;
            }
        }
    }

    bool ParseValue(JsonValue& out, int depth, std::string& error) {
        if (depth > kMaxJsonDepth) {
            error = "JSON lồng quá sâu (> 16).";
            return false;
        }
        SkipWs();
        if (pos_ >= s_.size()) {
            error = "Kết thúc JSON đột ngột.";
            return false;
        }
        char c = s_[pos_];
        if (c == '{') return ParseObject(out, depth + 1, error);
        if (c == '[') return ParseArray(out, depth + 1, error);
        if (c == '"') {
            out.type = JsonValue::Type::String;
            return ParseString(out.strVal, error);
        }
        if (c == 't') return MatchLiteral("true", out, true, error);
        if (c == 'f') return MatchLiteral("false", out, false, error);
        if (c == 'n') {
            if (s_.compare(pos_, 4, "null") == 0) {
                pos_ += 4;
                out.type = JsonValue::Type::Null;
                return true;
            }
            error = "Token không hợp lệ.";
            return false;
        }
        if (c == '-' || (c >= '0' && c <= '9')) return ParseNumber(out, error);
        error = "Ký tự JSON không hợp lệ.";
        return false;
    }

    bool MatchLiteral(const char* lit, JsonValue& out, bool val, std::string& error) {
        const size_t len = std::strlen(lit);
        if (s_.compare(pos_, len, lit) == 0) {
            pos_ += len;
            out.type = JsonValue::Type::Bool;
            out.boolVal = val;
            return true;
        }
        error = "Token boolean không hợp lệ.";
        return false;
    }

    static void AppendUtf8(std::string& out, std::uint32_t cp) {
        if (cp <= 0x7F) {
            out.push_back(static_cast<char>(cp));
        } else if (cp <= 0x7FF) {
            out.push_back(static_cast<char>(0xC0 | (cp >> 6)));
            out.push_back(static_cast<char>(0x80 | (cp & 0x3F)));
        } else if (cp <= 0xFFFF) {
            out.push_back(static_cast<char>(0xE0 | (cp >> 12)));
            out.push_back(static_cast<char>(0x80 | ((cp >> 6) & 0x3F)));
            out.push_back(static_cast<char>(0x80 | (cp & 0x3F)));
        } else if (cp <= 0x10FFFF) {
            out.push_back(static_cast<char>(0xF0 | (cp >> 18)));
            out.push_back(static_cast<char>(0x80 | ((cp >> 12) & 0x3F)));
            out.push_back(static_cast<char>(0x80 | ((cp >> 6) & 0x3F)));
            out.push_back(static_cast<char>(0x80 | (cp & 0x3F)));
        }
    }

    bool ParseHex4(std::uint32_t& out) {
        if (pos_ + 4 > s_.size()) return false;
        out = 0;
        for (int i = 0; i < 4; ++i) {
            char c = s_[pos_++];
            out <<= 4;
            if (c >= '0' && c <= '9') out |= static_cast<std::uint32_t>(c - '0');
            else if (c >= 'a' && c <= 'f') out |= static_cast<std::uint32_t>(10 + c - 'a');
            else if (c >= 'A' && c <= 'F') out |= static_cast<std::uint32_t>(10 + c - 'A');
            else return false;
        }
        return true;
    }

    bool ParseString(std::string& out, std::string& error) {
        if (pos_ >= s_.size() || s_[pos_] != '"') {
            error = "Chuỗi JSON thiếu dấu mở ngoặc kép.";
            return false;
        }
        ++pos_;
        out.clear();
        while (pos_ < s_.size()) {
            unsigned char c = static_cast<unsigned char>(s_[pos_++]);
            if (c == '"') return true;
            if (c < 0x20) {
                error = "Chuỗi JSON chứa ký tự điều khiển.";
                return false;
            }
            if (c != '\\') {
                out.push_back(static_cast<char>(c));
                continue;
            }
            if (pos_ >= s_.size()) {
                error = "Escape JSON chưa hoàn tất.";
                return false;
            }
            char esc = s_[pos_++];
            switch (esc) {
                case '"': out.push_back('"'); break;
                case '\\': out.push_back('\\'); break;
                case '/': out.push_back('/'); break;
                case 'b': out.push_back('\b'); break;
                case 'f': out.push_back('\f'); break;
                case 'n': out.push_back('\n'); break;
                case 'r': out.push_back('\r'); break;
                case 't': out.push_back('\t'); break;
                case 'u': {
                    std::uint32_t cp = 0;
                    if (!ParseHex4(cp)) {
                        error = "Escape \\uXXXX không hợp lệ.";
                        return false;
                    }
                    if (cp >= 0xD800 && cp <= 0xDBFF && pos_ + 2 <= s_.size() &&
                        s_[pos_] == '\\' && s_[pos_ + 1] == 'u') {
                        const size_t savedPos = pos_;
                        pos_ += 2;
                        std::uint32_t low = 0;
                        if (ParseHex4(low) && low >= 0xDC00 && low <= 0xDFFF) {
                            cp = 0x10000 + (((cp - 0xD800) << 10) | (low - 0xDC00));
                        } else {
                            pos_ = savedPos;
                        }
                    }
                    AppendUtf8(out, cp);
                    break;
                }
                default:
                    error = "Ký tự escape JSON không hợp lệ.";
                    return false;
            }
        }
        error = "Chuỗi JSON thiếu dấu đóng ngoặc kép.";
        return false;
    }

    bool ParseNumber(JsonValue& out, std::string& error) {
        const size_t start = pos_;
        if (s_[pos_] == '-') ++pos_;
        if (pos_ >= s_.size() || !std::isdigit(static_cast<unsigned char>(s_[pos_]))) {
            error = "Số JSON không hợp lệ.";
            return false;
        }
        while (pos_ < s_.size() && std::isdigit(static_cast<unsigned char>(s_[pos_]))) ++pos_;
        bool isFloat = false;
        if (pos_ < s_.size() && s_[pos_] == '.') {
            isFloat = true;
            ++pos_;
            if (pos_ >= s_.size() || !std::isdigit(static_cast<unsigned char>(s_[pos_]))) {
                error = "Phần thập phân JSON không hợp lệ.";
                return false;
            }
            while (pos_ < s_.size() && std::isdigit(static_cast<unsigned char>(s_[pos_]))) ++pos_;
        }
        if (pos_ < s_.size() && (s_[pos_] == 'e' || s_[pos_] == 'E')) {
            isFloat = true;
            ++pos_;
            if (pos_ < s_.size() && (s_[pos_] == '+' || s_[pos_] == '-')) ++pos_;
            if (pos_ >= s_.size() || !std::isdigit(static_cast<unsigned char>(s_[pos_]))) {
                error = "Số mũ JSON không hợp lệ.";
                return false;
            }
            while (pos_ < s_.size() && std::isdigit(static_cast<unsigned char>(s_[pos_]))) ++pos_;
        }
        const std::string token = s_.substr(start, pos_ - start);
        char* endPtr = nullptr;
        if (!isFloat) {
            errno = 0;
            long long v = std::strtoll(token.c_str(), &endPtr, 10);
            if (errno == 0 && endPtr == token.c_str() + token.size()) {
                out.type = JsonValue::Type::Int;
                out.intVal = v;
                out.doubleVal = static_cast<double>(v);
                return true;
            }
        }
        errno = 0;
        double d = std::strtod(token.c_str(), &endPtr);
        if (errno != 0 || endPtr != token.c_str() + token.size()) {
            error = "Không đọc được giá trị số JSON.";
            return false;
        }
        out.type = JsonValue::Type::Double;
        out.doubleVal = d;
        out.intVal = static_cast<std::int64_t>(d);
        return true;
    }

    bool ParseArray(JsonValue& out, int depth, std::string& error) {
        if (depth > kMaxJsonDepth) {
            error = "JSON lồng quá sâu (> 16).";
            return false;
        }
        ++pos_;
        out.type = JsonValue::Type::Array;
        out.arrVal.clear();
        SkipWs();
        if (pos_ < s_.size() && s_[pos_] == ']') {
            ++pos_;
            return true;
        }
        while (pos_ < s_.size()) {
            JsonValue elem;
            if (!ParseValue(elem, depth, error)) return false;
            out.arrVal.push_back(std::move(elem));
            SkipWs();
            if (pos_ >= s_.size()) break;
            if (s_[pos_] == ']') {
                ++pos_;
                return true;
            }
            if (s_[pos_] != ',') {
                error = "Mảng JSON thiếu dấu phẩy.";
                return false;
            }
            ++pos_;
        }
        error = "Mảng JSON thiếu dấu đóng ].";
        return false;
    }

    bool ParseObject(JsonValue& out, int depth, std::string& error) {
        if (depth > kMaxJsonDepth) {
            error = "JSON lồng quá sâu (> 16).";
            return false;
        }
        ++pos_;
        out.type = JsonValue::Type::Object;
        out.objVal.clear();
        SkipWs();
        if (pos_ < s_.size() && s_[pos_] == '}') {
            ++pos_;
            return true;
        }
        while (pos_ < s_.size()) {
            SkipWs();
            std::string key;
            if (!ParseString(key, error)) return false;
            SkipWs();
            if (pos_ >= s_.size() || s_[pos_] != ':') {
                error = "Object JSON thiếu dấu :.";
                return false;
            }
            ++pos_;
            JsonValue val;
            if (!ParseValue(val, depth, error)) return false;
            out.objVal[std::move(key)] = std::move(val);
            SkipWs();
            if (pos_ >= s_.size()) break;
            if (s_[pos_] == '}') {
                ++pos_;
                return true;
            }
            if (s_[pos_] != ',') {
                error = "Object JSON thiếu dấu phẩy.";
                return false;
            }
            ++pos_;
        }
        error = "Object JSON thiếu dấu đóng }.";
        return false;
    }

    const std::string& s_;
    size_t pos_ = 0;
};

static std::string ToLowerAscii(std::string s) {
    for (char& c : s) {
        if (c >= 'A' && c <= 'Z') c = static_cast<char>(c - 'A' + 'a');
    }
    return s;
}

static std::string EscapeJson(const std::string& s) {
    std::string out;
    out.reserve(s.size() + 8);
    for (unsigned char c : s) {
        switch (c) {
            case '"': out += "\\\""; break;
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

static const char* KindIdStr(DeviceKind k) {
    switch (k) {
        case DeviceKind::Mouse: return "mouse";
        case DeviceKind::Headset: return "headset";
        case DeviceKind::Keyboard: return "keyboard";
        case DeviceKind::Gamepad: return "gamepad";
        case DeviceKind::Phone: return "phone";
        case DeviceKind::Microphone: return "microphone";
        case DeviceKind::Speaker: return "speaker";
        case DeviceKind::Touchpad: return "touchpad";
        default: return "other";
    }
}

static bool ParseKindStr(const std::string& raw, DeviceKind& out) {
    const std::string s = ToLowerAscii(raw);
    if (s == "mouse") { out = DeviceKind::Mouse; return true; }
    if (s == "headset") { out = DeviceKind::Headset; return true; }
    if (s == "keyboard") { out = DeviceKind::Keyboard; return true; }
    if (s == "gamepad") { out = DeviceKind::Gamepad; return true; }
    if (s == "other" || s == "laptop") { out = DeviceKind::Other; return true; }
    return false;
}

static bool ParseU16(const JsonValue& v, USHORT& out) {
    if (v.type == JsonValue::Type::Int) {
        if (v.intVal < 0 || v.intVal > 65535) return false;
        out = static_cast<USHORT>(v.intVal);
        return true;
    }
    if (v.type == JsonValue::Type::String) {
        std::string s = v.strVal;
        while (!s.empty() && std::isspace(static_cast<unsigned char>(s.front()))) s.erase(s.begin());
        while (!s.empty() && std::isspace(static_cast<unsigned char>(s.back()))) s.pop_back();
        if (s.size() >= 2 && s[0] == '0' && (s[1] == 'x' || s[1] == 'X')) s.erase(0, 2);
        if (s.empty() || s.size() > 4) return false;
        unsigned long val = 0;
        for (char c : s) {
            val <<= 4;
            if (c >= '0' && c <= '9') val |= static_cast<unsigned long>(c - '0');
            else if (c >= 'a' && c <= 'f') val |= static_cast<unsigned long>(10 + c - 'a');
            else if (c >= 'A' && c <= 'F') val |= static_cast<unsigned long>(10 + c - 'A');
            else return false;
        }
        out = static_cast<USHORT>(val);
        return true;
    }
    return false;
}

static bool ParseHexBytes(const std::string& raw, std::vector<BYTE>& bytes, std::vector<bool>& wildcards, bool allowWildcard) {
    bytes.clear();
    wildcards.clear();
    std::string tok;
    auto flushTok = [&]() -> bool {
        if (tok.empty()) return true;
        if (tok.size() >= 2 && tok[0] == '0' && (tok[1] == 'x' || tok[1] == 'X')) tok.erase(0, 2);
        if (tok == "??") {
            if (!allowWildcard) return false;
            bytes.push_back(0);
            wildcards.push_back(true);
            tok.clear();
            return true;
        }
        if (tok.empty() || tok.size() > 2) return false;
        unsigned val = 0;
        for (char c : tok) {
            val <<= 4;
            if (c >= '0' && c <= '9') val |= static_cast<unsigned>(c - '0');
            else if (c >= 'a' && c <= 'f') val |= static_cast<unsigned>(10 + c - 'a');
            else if (c >= 'A' && c <= 'F') val |= static_cast<unsigned>(10 + c - 'A');
            else return false;
        }
        bytes.push_back(static_cast<BYTE>(val));
        wildcards.push_back(false);
        tok.clear();
        return true;
    };

    for (char c : raw) {
        if (c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == ':' || c == ',' || c == '-') {
            if (!flushTok()) return false;
        } else {
            tok.push_back(c);
        }
    }
    if (!flushTok()) return false;
    return !bytes.empty();
}

static bool IsValidId(const std::string& id) {
    if (id.empty() || id.size() > 64) return false;
    auto isStart = [](unsigned char c) { return (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'); };
    auto isBody = [](unsigned char c) {
        return (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '.' || c == '_' || c == '-';
    };
    if (!isStart(static_cast<unsigned char>(id[0]))) return false;
    for (size_t i = 1; i < id.size(); ++i) {
        if (!isBody(static_cast<unsigned char>(id[i]))) return false;
    }
    return true;
}

struct ChecksumRule {
    std::string type;
    int startByte = 0;
    int endByte = 0;
    int targetByte = 0;
};

struct ResponseRule {
    bool hasFeatureReportId = false;
    BYTE featureReportId = 0;
    bool hasStripReportId = false;
    bool stripReportId = false;
    std::vector<BYTE> matchPrefix;
    std::vector<bool> matchWildcard;
    int percentByte = 0;
    int percentMask = 255;
    int percentShift = 0;
    bool hasPercentScale = false;
    int minRaw = 0;
    int maxRaw = 100;
    bool hasValueMap = false;
    std::map<int, int> valueMap;
    std::vector<int> sleepValues;
    bool hasCharging = false;
    int chargingByte = 0;
    int chargingMask = 1;
    int chargingEquals = 1;
    bool hasFull = false;
    int fullByte = 0;
    int fullMask = 1;
    int fullEquals = 1;
};

struct QueryRule {
    std::string transport;
    std::vector<BYTE> requestBytes;
    bool hasChecksum = false;
    ChecksumRule checksum;
    int timeoutMs = 250;
    int maxReads = 4;
    ResponseRule response;
};

struct CustomDriverDef {
    std::string id;
    std::wstring idWide;
    std::wstring name;
    DeviceKind kind = DeviceKind::Other;
    std::wstring via;
    bool enabled = true;
    bool overrideBuiltin = false;
    USHORT vid = 0;
    std::vector<USHORT> pids;
    int iface = -1;
    bool hasUsagePage = false;
    USHORT usagePage = 0;
    bool hasUsage = false;
    USHORT usage = 0;
    int minInLen = 0;
    int minOutLen = 0;
    int minFeatLen = 0;
    std::string mode;
    std::string family;
    QueryRule query;
};

static bool IsSupportedFamily(const std::string& f) {
    static const char* kFamilies[] = {
        "compx", "raigor", "nordic", "launcher", "darmoshark_nrf", "nuphy", "cbmouse",
        "holtek", "icarus", "sinowealth", "bitmouse", "semico", "telink", "mchose_g3",
        "evision", "drivercore", "race", "nearlink", "blk"
    };
    for (const char* name : kFamilies) {
        if (f == name) return true;
    }
    return false;
}

static bool ReadFileUtf8Limited(const std::wstring& path, std::string& out, std::string& error) {
    HANDLE h = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                           nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (h == INVALID_HANDLE_VALUE) {
        error = "Không mở được file driver.";
        return false;
    }
    LARGE_INTEGER sz{};
    if (!GetFileSizeEx(h, &sz) || sz.QuadPart <= 0 || static_cast<size_t>(sz.QuadPart) > kMaxFileBytes) {
        CloseHandle(h);
        error = "File rỗng hoặc vượt quá giới hạn 64 KB.";
        return false;
    }
    out.resize(static_cast<size_t>(sz.QuadPart));
    DWORD read = 0;
    BOOL ok = ReadFile(h, out.data(), static_cast<DWORD>(out.size()), &read, nullptr);
    CloseHandle(h);
    if (!ok || read == 0) {
        error = "Không đọc được nội dung file.";
        return false;
    }
    out.resize(read);
    return true;
}

static bool ParseDriverJson(const std::string& text, std::shared_ptr<CustomDriverDef>& out, std::string& error) {
    JsonValue root;
    JsonParser parser(text);
    if (!parser.Parse(root, error)) return false;
    if (root.type != JsonValue::Type::Object) {
        error = "Root JSON phải là object.";
        return false;
    }

    const auto* ver = root.Get("schemaVersion");
    if (!ver || ver->type != JsonValue::Type::Int || ver->intVal != 1) {
        error = "schemaVersion bắt buộc phải bằng 1.";
        return false;
    }

    auto def = std::make_shared<CustomDriverDef>();
    const auto* idEl = root.Get("id");
    if (!idEl || idEl->type != JsonValue::Type::String || !IsValidId(idEl->strVal)) {
        error = "id không hợp lệ.";
        return false;
    }
    def->id = idEl->strVal;
    def->idWide = Utf8ToWide(def->id);

    const auto* nameEl = root.Get("name");
    if (!nameEl || nameEl->type != JsonValue::Type::String || nameEl->strVal.empty()) {
        error = "name bắt buộc (1..80 ký tự).";
        return false;
    }
    const std::wstring nameWide = Utf8ToWide(nameEl->strVal);
    if (nameWide.empty() || nameWide.size() > 80) {
        error = "name bắt buộc (1..80 ký tự).";
        return false;
    }
    def->name = nameWide;

    const auto* kindEl = root.Get("kind");
    if (!kindEl || kindEl->type != JsonValue::Type::String || !ParseKindStr(kindEl->strVal, def->kind)) {
        error = "kind không hợp lệ.";
        return false;
    }

    const auto* viaEl = root.Get("via");
    if (viaEl && viaEl->type == JsonValue::Type::String && !viaEl->strVal.empty()) {
        std::wstring viaWide = Utf8ToWide(viaEl->strVal);
        if (viaWide.size() > 40) viaWide.resize(40);
        def->via = std::move(viaWide);
    } else {
        def->via = L"Custom HID";
    }

    const auto* enEl = root.Get("enabled");
    if (enEl && enEl->type == JsonValue::Type::Bool) def->enabled = enEl->boolVal;

    const auto* ovEl = root.Get("overrideBuiltin");
    if (ovEl && ovEl->type == JsonValue::Type::Bool) def->overrideBuiltin = ovEl->boolVal;

    const auto* matchEl = root.Get("match");
    if (!matchEl || matchEl->type != JsonValue::Type::Object) {
        error = "Thiếu object match.";
        return false;
    }
    const auto* vidEl = matchEl->Get("vid");
    if (!vidEl || !ParseU16(*vidEl, def->vid) || def->vid == 0) {
        error = "match.vid không hợp lệ.";
        return false;
    }
    const auto* pidsEl = matchEl->Get("pids");
    if (!pidsEl || pidsEl->type != JsonValue::Type::Array || pidsEl->arrVal.empty() || pidsEl->arrVal.size() > 32) {
        error = "match.pids cần 1..32 phần tử.";
        return false;
    }
    for (const auto& pe : pidsEl->arrVal) {
        USHORT pid = 0;
        if (!ParseU16(pe, pid) || pid == 0) {
            error = "match.pids chứa giá trị không hợp lệ.";
            return false;
        }
        def->pids.push_back(pid);
    }
    if (const auto* ifaceEl = matchEl->Get("iface")) {
        if (ifaceEl->type != JsonValue::Type::Int || ifaceEl->intVal < -1 || ifaceEl->intVal > 15) {
            error = "match.iface phải từ -1 đến 15.";
            return false;
        }
        def->iface = static_cast<int>(ifaceEl->intVal);
    }
    if (const auto* upEl = matchEl->Get("usagePage"); upEl && upEl->type != JsonValue::Type::Null) {
        if (!ParseU16(*upEl, def->usagePage)) {
            error = "match.usagePage không hợp lệ.";
            return false;
        }
        def->hasUsagePage = true;
    }
    if (const auto* uEl = matchEl->Get("usage"); uEl && uEl->type != JsonValue::Type::Null) {
        if (!ParseU16(*uEl, def->usage)) {
            error = "match.usage không hợp lệ.";
            return false;
        }
        def->hasUsage = true;
    }
    auto readNonNeg = [&](const char* k, int& dst) -> bool {
        const auto* e = matchEl->Get(k);
        if (!e || e->type == JsonValue::Type::Null) return true;
        if (e->type != JsonValue::Type::Int || e->intVal < 0) return false;
        dst = static_cast<int>(e->intVal);
        return true;
    };
    if (!readNonNeg("minInLen", def->minInLen) ||
        !readNonNeg("minOutLen", def->minOutLen) ||
        !readNonNeg("minFeatLen", def->minFeatLen)) {
        error = "minInLen/minOutLen/minFeatLen phải >= 0.";
        return false;
    }

    const auto* modeEl = root.Get("mode");
    if (!modeEl || modeEl->type != JsonValue::Type::String) {
        error = "Thiếu mode.";
        return false;
    }
    def->mode = ToLowerAscii(modeEl->strVal);

    if (def->mode == "family") {
        const auto* famEl = root.Get("family");
        if (!famEl || famEl->type != JsonValue::Type::String) {
            error = "Thiếu family.";
            return false;
        }
        def->family = ToLowerAscii(famEl->strVal);
        if (!IsSupportedFamily(def->family)) {
            error = "family không được hỗ trợ.";
            return false;
        }
        out = std::move(def);
        return true;
    }

    if (def->mode != "hid_query") {
        error = "mode phải là 'family' hoặc 'hid_query'.";
        return false;
    }

    const auto* qEl = root.Get("query");
    if (!qEl || qEl->type != JsonValue::Type::Object) {
        error = "Thiếu object query.";
        return false;
    }
    const auto* trEl = qEl->Get("transport");
    if (!trEl || trEl->type != JsonValue::Type::String) {
        error = "Thiếu query.transport.";
        return false;
    }
    def->query.transport = ToLowerAscii(trEl->strVal);
    if (def->query.transport != "feature" && def->query.transport != "output_input") {
        error = "query.transport phải là 'feature' hoặc 'output_input'.";
        return false;
    }

    if (const auto* reqEl = qEl->Get("requestHex"); reqEl && reqEl->type == JsonValue::Type::String && !reqEl->strVal.empty()) {
        std::vector<bool> dummy;
        if (!ParseHexBytes(reqEl->strVal, def->query.requestBytes, dummy, false) ||
            def->query.requestBytes.size() > kMaxRequestBytes) {
            error = "query.requestHex không hợp lệ hoặc > 128 byte.";
            return false;
        }
    } else if (def->query.transport == "output_input") {
        error = "query.requestHex bắt buộc cho output_input.";
        return false;
    }

    if (const auto* csEl = qEl->Get("checksum"); csEl && csEl->type == JsonValue::Type::Object) {
        const auto* tEl = csEl->Get("type");
        std::string t = (tEl && tEl->type == JsonValue::Type::String) ? ToLowerAscii(tEl->strVal) : "none";
        if (t != "none") {
            if (t != "sum8" && t != "xor8" && t != "neg_sum8" && t != "sum8_55") {
                error = "query.checksum.type không hợp lệ.";
                return false;
            }
            const auto* sb = csEl->Get("startByte");
            const auto* eb = csEl->Get("endByte");
            const auto* tb = csEl->Get("targetByte");
            if (!sb || !eb || !tb || sb->type != JsonValue::Type::Int || eb->type != JsonValue::Type::Int || tb->type != JsonValue::Type::Int) {
                error = "query.checksum thiếu startByte/endByte/targetByte.";
                return false;
            }
            if (sb->intVal < 0 || eb->intVal < sb->intVal || tb->intVal < 0 ||
                static_cast<size_t>(eb->intVal) >= def->query.requestBytes.size() ||
                static_cast<size_t>(tb->intVal) >= def->query.requestBytes.size()) {
                error = "query.checksum vượt phạm vi requestHex.";
                return false;
            }
            def->query.hasChecksum = true;
            def->query.checksum = ChecksumRule{ t, static_cast<int>(sb->intVal), static_cast<int>(eb->intVal), static_cast<int>(tb->intVal) };
        }
    }

    if (const auto* toEl = qEl->Get("timeoutMs"); toEl && toEl->type == JsonValue::Type::Int) {
        def->query.timeoutMs = std::clamp(static_cast<int>(toEl->intVal), 50, 1000);
    }
    if (const auto* mrEl = qEl->Get("maxReads"); mrEl && mrEl->type == JsonValue::Type::Int) {
        def->query.maxReads = std::clamp(static_cast<int>(mrEl->intVal), 1, 8);
    }

    const auto* rEl = qEl->Get("response");
    if (!rEl || rEl->type != JsonValue::Type::Object) {
        error = "Thiếu query.response.";
        return false;
    }
    auto& r = def->query.response;
    if (const auto* frEl = rEl->Get("featureReportId"); frEl && frEl->type == JsonValue::Type::Int) {
        if (frEl->intVal < 0 || frEl->intVal > 255) {
            error = "response.featureReportId phải 0..255.";
            return false;
        }
        r.hasFeatureReportId = true;
        r.featureReportId = static_cast<BYTE>(frEl->intVal);
    }
    if (const auto* srEl = rEl->Get("stripReportId"); srEl && srEl->type == JsonValue::Type::Bool) {
        r.hasStripReportId = true;
        r.stripReportId = srEl->boolVal;
    }
    if (const auto* mpEl = rEl->Get("matchPrefixHex"); mpEl && mpEl->type == JsonValue::Type::String && !mpEl->strVal.empty()) {
        if (!ParseHexBytes(mpEl->strVal, r.matchPrefix, r.matchWildcard, true)) {
            error = "response.matchPrefixHex không hợp lệ.";
            return false;
        }
    }
    const auto* pbEl = rEl->Get("percentByte");
    if (!pbEl || pbEl->type != JsonValue::Type::Int || pbEl->intVal < 0 || pbEl->intVal > 127) {
        error = "response.percentByte bắt buộc (0..127).";
        return false;
    }
    r.percentByte = static_cast<int>(pbEl->intVal);

    if (const auto* pmEl = rEl->Get("percentMask")) {
        if (pmEl->type != JsonValue::Type::Int || pmEl->intVal < 1 || pmEl->intVal > 255) {
            error = "response.percentMask phải 1..255.";
            return false;
        }
        r.percentMask = static_cast<int>(pmEl->intVal);
    }
    if (const auto* psEl = rEl->Get("percentShift")) {
        if (psEl->type != JsonValue::Type::Int || psEl->intVal < 0 || psEl->intVal > 7) {
            error = "response.percentShift phải 0..7.";
            return false;
        }
        r.percentShift = static_cast<int>(psEl->intVal);
    }
    if (const auto* scEl = rEl->Get("percentScale"); scEl && scEl->type == JsonValue::Type::Object) {
        const auto* mn = scEl->Get("minRaw");
        const auto* mx = scEl->Get("maxRaw");
        if (!mn || !mx || mn->type != JsonValue::Type::Int || mx->type != JsonValue::Type::Int ||
            mn->intVal < -1000000 || mx->intVal > 1000000 || mx->intVal <= mn->intVal) {
            error = "response.percentScale cần minRaw < maxRaw trong khoảng [-1000000..1000000].";
            return false;
        }
        r.hasPercentScale = true;
        r.minRaw = static_cast<int>(mn->intVal);
        r.maxRaw = static_cast<int>(mx->intVal);
    }
    if (const auto* vmEl = rEl->Get("valueMap"); vmEl && vmEl->type == JsonValue::Type::Object) {
        r.hasValueMap = true;
        for (const auto& kv : vmEl->objVal) {
            if (kv.second.type != JsonValue::Type::Int || kv.second.intVal < 0 || kv.second.intVal > 100) {
                error = "response.valueMap value phải 0..100.";
                return false;
            }
            char* endp = nullptr;
            long rk = std::strtol(kv.first.c_str(), &endp, 10);
            if (endp != kv.first.c_str() + kv.first.size()) {
                error = "response.valueMap key phải là số nguyên.";
                return false;
            }
            r.valueMap[static_cast<int>(rk)] = static_cast<int>(kv.second.intVal);
        }
    }
    if (r.hasPercentScale && r.hasValueMap) {
        error = "percentScale và valueMap không dùng đồng thời.";
        return false;
    }
    if (const auto* svEl = rEl->Get("sleepValues"); svEl && svEl->type == JsonValue::Type::Array) {
        for (const auto& sv : svEl->arrVal) {
            if (sv.type == JsonValue::Type::Int) r.sleepValues.push_back(static_cast<int>(sv.intVal));
        }
    }
    if (const auto* cbEl = rEl->Get("chargingByte"); cbEl && cbEl->type == JsonValue::Type::Int) {
        if (cbEl->intVal < 0 || cbEl->intVal > 127) {
            error = "response.chargingByte không hợp lệ.";
            return false;
        }
        r.hasCharging = true;
        r.chargingByte = static_cast<int>(cbEl->intVal);
        if (const auto* cm = rEl->Get("chargingMask"); cm && cm->type == JsonValue::Type::Int)
            r.chargingMask = std::clamp(static_cast<int>(cm->intVal), 0, 255);
        r.chargingEquals = r.chargingMask;
        if (const auto* ce = rEl->Get("chargingEquals"); ce && ce->type == JsonValue::Type::Int)
            r.chargingEquals = std::clamp(static_cast<int>(ce->intVal), 0, 255);
    }
    if (const auto* fbEl = rEl->Get("fullByte"); fbEl && fbEl->type == JsonValue::Type::Int) {
        if (fbEl->intVal < 0 || fbEl->intVal > 127) {
            error = "response.fullByte không hợp lệ.";
            return false;
        }
        r.hasFull = true;
        r.fullByte = static_cast<int>(fbEl->intVal);
        if (const auto* fm = rEl->Get("fullMask"); fm && fm->type == JsonValue::Type::Int)
            r.fullMask = std::clamp(static_cast<int>(fm->intVal), 0, 255);
        r.fullEquals = r.fullMask;
        if (const auto* fe = rEl->Get("fullEquals"); fe && fe->type == JsonValue::Type::Int)
            r.fullEquals = std::clamp(static_cast<int>(fe->intVal), 0, 255);
    }

    out = std::move(def);
    return true;
}

static bool FamilyMatchesDefaultLayout(const std::string& family, const HidColl& c) {
    if (family == "compx") return c.page() == 0xFF02 && c.usage() == 0x0002 && c.inLen() == 17 && c.outLen() == 17;
    if (family == "raigor") return c.page() == 0xFFB5 && c.usage() == 0x0001 && c.inLen() == 8 && c.outLen() == 8;
    if (family == "nordic") return c.page() == 0xFFA0 && c.usage() == 0x0001 && c.inLen() == 0 && c.outLen() == 0 && c.featLen() == 74;
    if (family == "launcher" || family == "darmoshark_nrf") return c.page() == 0xFF0A && c.usage() == 0x0001 && c.inLen() == 65 && c.outLen() == 65;
    if (family == "nuphy") return c.page() == 0x0001 && c.usage() == 0x0000 && c.inLen() == 65 && c.outLen() == 65 && c.featLen() == 0;
    if (family == "cbmouse") return c.page() == 0xFF02 && c.usage() == 0x0000 && c.inLen() == 33 && c.outLen() == 33;
    if (family == "holtek") return c.page() == 0xFF10 && c.usage() == 0x0001 && c.inLen() == 65 && c.outLen() == 65 && c.featLen() == 9;
    if (family == "icarus") return c.page() == 0xFFB2 && c.usage() == 0x0001 && c.inLen() == 64 && c.outLen() == 64;
    if (family == "sinowealth") return c.iface == 1 && c.page() == 0xFF00 && c.usage() == 0x0001 && c.featLen() == 8 && c.inLen() == 0 && c.outLen() == 0;
    if (family == "bitmouse") return c.page() == 0xFF05 && c.usage() == 0x0001 && c.inLen() == 64 && c.outLen() == 64;
    if (family == "semico") return c.iface == 0 && c.page() == 0xFF02 && c.usage() == 0x0002 && c.inLen() == 65 && c.outLen() == 65;
    if (family == "telink") return c.page() == 0x008C && c.usage() == 0x0001 && c.inLen() == 33 && c.outLen() == 33 && c.featLen() == 1001;
    if (family == "mchose_g3") return c.page() == 0xFF01 && c.usage() == 0x0010 && c.inLen() == 65 && c.outLen() == 65;
    if (family == "evision") return c.page() == 0xFF1C && c.usage() == 0x0092 && c.inLen() == 64 && c.outLen() == 64;
    if (family == "drivercore") return c.page() == 0xFFFF && c.usage() == 0x0000 && c.inLen() == 0 && c.outLen() == 0 && c.featLen() == 65;
    if (family == "race") return c.page() == 0xFF13 && c.usage() == 0x0001 && c.inLen() == 62 && c.outLen() == 62;
    if (family == "nearlink") return c.page() == 0xFFA0 && c.usage() == 0x0002 && c.outLen() > 0 && c.inLen() > 0;
    if (family == "blk") return c.page() == 0xFF90 && c.usage() == 0x0001 && c.inLen() == c.outLen() && (c.inLen() == 64 || c.inLen() == 65) && c.featLen() == 0;
    return false;
}

static bool CollectionMatches(const CustomDriverDef& def, const HidColl& c) {
    if (c.vid != def.vid) return false;
    if (std::find(def.pids.begin(), def.pids.end(), c.pid) == def.pids.end()) return false;
    if (def.mode == "family" && !FamilyMatchesDefaultLayout(def.family, c)) return false;
    if (def.iface >= 0 && c.iface != def.iface) return false;
    if (def.hasUsagePage && c.page() != def.usagePage) return false;
    if (def.hasUsage && c.usage() != def.usage) return false;
    if (c.inLen() < def.minInLen || c.outLen() < def.minOutLen || c.featLen() < def.minFeatLen) return false;
    return true;
}

static bool IsProductBootloader(const std::vector<HidColl>& colls, USHORT vid, USHORT pid) {
    for (const auto& c : colls) {
        if (c.vid == vid && c.pid == pid) {
            if (!c.product.empty() && autodetect::LooksLikeBootloader(c.product))
                return true;
            if (!c.path.empty() && autodetect::LooksLikeBootloader(HidProduct(c)))
                return true;
        }
    }
    return false;
}

static bool ReadFamily(const std::string& family, const HidColl& c, DeviceStatus& status) {
    if (family == "compx") {
        HidDev dev;
        if (!dev.Open(c)) return false;
        std::vector<BYTE> reply;
        bool answered = false;
        if (KysonaQuery(dev, 0x03, reply)) {
            answered = true;
            status.connected = reply[6] != 0;
        }
        if ((!answered || status.connected) && KysonaQuery(dev, 0x04, reply)) {
            answered = true;
            status.connected = true;
            if (reply[6] <= 100) status.percent = reply[6];
            status.charging = reply[7] != 0;
            status.chargeKnown = true;
            status.millivolts = (reply[8] << 8) | reply[9];
        } else if (answered && status.connected) {
            status.asleep = true;
        }
        return answered;
    }
    if (family == "raigor") {
        HidDev dev;
        int pct = -1;
        if (!dev.Open(c) || !RaigorQueryBattery(dev, pct)) return false;
        status.percent = pct;
        status.chargeKnown = false;
        return true;
    }
    if (family == "nordic") {
        HidDev dev;
        if (!dev.OpenFeatureOnly(c) || !NordicStatusRead(dev, false, status)) return false;
        status.chargeKnown = true;
        return true;
    }
    if (family == "launcher") {
        int pct = -1;
        bool chg = false;
        if (!LauncherReadBattery(c, pct, chg)) return false;
        status.percent = pct;
        status.charging = chg;
        status.chargeKnown = chg;
        return true;
    }
    if (family == "darmoshark_nrf") {
        int pct = -1;
        if (!DarmosharkNrfQuery(c, pct)) return false;
        status.percent = pct;
        status.chargeKnown = false;
        return true;
    }
    if (family == "nuphy") {
        int pct = -1;
        bool chg = false;
        if (!NuphyQueryBattery(c, pct, chg)) return false;
        status.percent = pct;
        status.charging = chg;
        status.chargeKnown = true;
        return true;
    }
    if (family == "cbmouse") {
        int pct = -1;
        bool chg = false;
        if (!CbmouseReadBattery(c, pct, chg)) return false;
        status.percent = pct;
        status.charging = chg;
        status.chargeKnown = true;
        return true;
    }
    if (family == "holtek") {
        HidDev dev;
        if (!dev.Open(c) || !HoltekQueryBattery(dev, status)) return false;
        status.chargeKnown = true;
        return true;
    }
    if (family == "icarus") {
        int pct = -1;
        if (!IcarusQueryBattery(c, pct)) return false;
        status.percent = pct;
        status.chargeKnown = false;
        return true;
    }
    if (family == "sinowealth") {
        HidDev dev;
        if (!dev.OpenFeatureOnly(c) || !SinowealthQuery(dev, status)) return false;
        status.chargeKnown = true;
        return true;
    }
    if (family == "bitmouse") {
        HidDev dev;
        if (!dev.Open(c)) return false;
        int level = BitmouseQuery(dev, 0x07);
        if (level < 1 || level > 100) return false;
        status.percent = level;
        status.charging = BitmouseQuery(dev, 0x0F) == 1;
        status.chargeKnown = true;
        return true;
    }
    if (family == "semico") {
        HidDev dev;
        return dev.Open(c) && SemicoQuery(dev, status);
    }
    if (family == "telink") {
        return TelinkStatusRead(c, c.vid, status);
    }
    if (family == "mchose_g3") {
        int pct = -1;
        bool chg = false;
        if (!MchoseG3Query(c, pct, chg)) return false;
        status.percent = pct;
        status.charging = chg;
        status.chargeKnown = true;
        return true;
    }
    if (family == "evision") {
        HidDev dev;
        if (!dev.Open(c) || !EvisionReadBattery(dev, status)) return false;
        status.chargeKnown = true;
        return true;
    }
    if (family == "drivercore") {
        HidDev dev;
        int pct = -1;
        bool chg = false;
        if (!dev.OpenFeatureOnly(c) || !DriverCoreRead(dev, pct, chg)) return false;
        status.connected = pct > 0;
        if (pct > 0) status.percent = pct;
        status.charging = chg;
        status.chargeKnown = true;
        return true;
    }
    if (family == "race") {
        int level = RaceReadLevel(c);
        if (level < 0) return false;
        status.percent = level;
        status.chargeKnown = false;
        return true;
    }
    if (family == "nearlink") {
        int pct = -1;
        if (!NearLinkQueryBattery(c, pct)) return false;
        status.percent = pct;
        status.chargeKnown = false;
        return true;
    }
    if (family == "blk") {
        BlkReading r = BlkQuery(c);
        if (!r.answered) return false;
        if (r.off) {
            status.asleep = true;
        } else {
            status.percent = r.percent;
            status.charging = r.charging;
            status.full = r.full;
            status.chargeKnown = true;
        }
        return true;
    }
    return false;
}

static void ApplyChecksum(std::vector<BYTE>& buf, const ChecksumRule& cs) {
    if (cs.targetByte < 0 || static_cast<size_t>(cs.targetByte) >= buf.size()) return;
    if (cs.startByte < 0 || cs.endByte < cs.startByte || static_cast<size_t>(cs.endByte) >= buf.size()) return;
    unsigned sum = 0;
    unsigned x = 0;
    for (int i = cs.startByte; i <= cs.endByte; ++i) {
        sum += buf[static_cast<size_t>(i)];
        x ^= buf[static_cast<size_t>(i)];
    }
    if (cs.type == "sum8") buf[static_cast<size_t>(cs.targetByte)] = static_cast<BYTE>(sum & 0xFF);
    else if (cs.type == "xor8") buf[static_cast<size_t>(cs.targetByte)] = static_cast<BYTE>(x & 0xFF);
    else if (cs.type == "neg_sum8") buf[static_cast<size_t>(cs.targetByte)] = static_cast<BYTE>((0 - sum) & 0xFF);
    else if (cs.type == "sum8_55") buf[static_cast<size_t>(cs.targetByte)] = static_cast<BYTE>((0x55 - sum) & 0xFF);
}

static bool MatchesPrefix(const std::vector<BYTE>& buf, const ResponseRule& r) {
    if (r.matchPrefix.empty()) return true;
    if (buf.size() < r.matchPrefix.size()) return false;
    for (size_t i = 0; i < r.matchPrefix.size(); ++i) {
        if (!r.matchWildcard[i] && buf[i] != r.matchPrefix[i]) return false;
    }
    return true;
}

static bool ExtractResponse(const std::vector<BYTE>& rawBuf, const ResponseRule& r, bool defaultStripZero, DeviceStatus& status) {
    std::vector<BYTE> buf = rawBuf;
    bool strip = r.hasStripReportId ? r.stripReportId : defaultStripZero;
    if (strip && !buf.empty() && buf[0] == 0x00) {
        buf.erase(buf.begin());
    }
    if (!MatchesPrefix(buf, r)) return false;
    if (static_cast<size_t>(r.percentByte) >= buf.size()) return false;

    int rawVal = (buf[static_cast<size_t>(r.percentByte)] & r.percentMask) >> r.percentShift;
    for (int sv : r.sleepValues) {
        if (rawVal == sv) {
            status.asleep = true;
            status.connected = true;
            status.percent = -1;
            return true;
        }
    }

    int pct = -1;
    if (r.hasValueMap) {
        auto it = r.valueMap.find(rawVal);
        if (it == r.valueMap.end()) return false;
        pct = std::clamp(it->second, 0, 100);
    } else if (r.hasPercentScale) {
        if (r.maxRaw <= r.minRaw) return false;
        double span = static_cast<double>(r.maxRaw) - static_cast<double>(r.minRaw);
        double frac = (static_cast<double>(rawVal) - static_cast<double>(r.minRaw)) / span;
        if (!std::isfinite(frac)) return false;
        pct = std::clamp(static_cast<int>(std::lround(frac * 100.0)), 0, 100);
    } else {
        // Reject unscaled garbage bytes > 100 instead of clamping to 100%.
        if (rawVal < 0 || rawVal > 100) return false;
        pct = rawVal;
    }

    status.percent = pct;
    status.connected = true;
    status.asleep = false;
    if (r.hasCharging && static_cast<size_t>(r.chargingByte) < buf.size()) {
        status.charging = (buf[static_cast<size_t>(r.chargingByte)] & r.chargingMask) == r.chargingEquals;
        status.chargeKnown = true;
    } else {
        status.chargeKnown = false;
    }
    if (r.hasFull && static_cast<size_t>(r.fullByte) < buf.size()) {
        status.full = (buf[static_cast<size_t>(r.fullByte)] & r.fullMask) == r.fullEquals;
    }
    return true;
}

static bool ReadHidQuery(const QueryRule& q, const HidColl& c, DeviceStatus& status) {
    HidDev dev;
    if (q.transport == "feature") {
        if (c.featLen() == 0) return false;
        if (!dev.OpenFeatureOnly(c) && !dev.Open(c)) return false;

        BYTE reportId = q.response.hasFeatureReportId
                            ? q.response.featureReportId
                            : (q.requestBytes.empty() ? 0 : q.requestBytes[0]);

        if (!q.requestBytes.empty()) {
            if (c.featLen() < q.requestBytes.size()) return false;
            std::vector<BYTE> out(c.featLen(), 0);
            std::memcpy(out.data(), q.requestBytes.data(), q.requestBytes.size());
            if (q.hasChecksum) ApplyChecksum(out, q.checksum);
            if (!dev.SetFeature(out)) return false;
        }

        std::vector<BYTE> reply;
        if (!dev.GetFeature(reportId, reply) || reply.empty()) return false;
        // upstream/hid.cpp GetFeature leaves out[0] = reportId intact.
        return ExtractResponse(reply, q.response, /*defaultStripZero=*/false, status);
    }

    // output_input
    if (c.outLen() == 0 || c.inLen() == 0 || q.requestBytes.empty()) return false;
    if (c.outLen() < q.requestBytes.size()) return false;
    if (!dev.Open(c)) return false;

    std::vector<BYTE> out(c.outLen(), 0);
    std::memcpy(out.data(), q.requestBytes.data(), q.requestBytes.size());
    if (q.hasChecksum) ApplyChecksum(out, q.checksum);

    dev.Flush();
    const std::uint64_t deadline = GetTickCount64() + static_cast<std::uint64_t>(q.timeoutMs);
    auto remainingMs = [&]() -> int {
        const std::uint64_t now = GetTickCount64();
        return now >= deadline ? 0 : static_cast<int>(deadline - now);
    };

    std::vector<BYTE> reply;
    bool writeOk = false;
    int left = remainingMs();
    if (left <= 0) return false;
    int got = dev.WriteAndRead(out, reply, left, &writeOk);
    if (got <= 0 && !writeOk) {
        left = remainingMs();
        if (left > 0)
            got = dev.SetOutputAndRead(out, reply, left);
    }
    if (got > 0 && ExtractResponse(reply, q.response, /*defaultStripZero=*/false, status))
        return true;

    for (int i = 1; i < q.maxReads; ++i) {
        left = remainingMs();
        if (left <= 0) break;
        reply.clear();
        got = dev.Read(reply, left);
        if (got <= 0) break;
        if (ExtractResponse(reply, q.response, /*defaultStripZero=*/false, status))
            return true;
    }
    return false;
}

static std::wstring MakeCustomKey(const CustomDriverDef& def, USHORT vid, USHORT pid) {
    wchar_t buf[160];
    swprintf(buf, 160, L"custom:%s:%04x:%04x", def.idWide.c_str(), vid, pid);
    return buf;
}

std::wstring DefaultCustomDriversDirectory() {
    wchar_t localAppData[MAX_PATH]{};
    DWORD len = GetEnvironmentVariableW(L"LOCALAPPDATA", localAppData, MAX_PATH);
    if (len == 0 || len >= MAX_PATH) return L"";
    return std::wstring(localAppData) + L"\\FloatingIsland\\battery-drivers";
}

CustomDriverEngine::CustomDriverEngine() : dir_(DefaultCustomDriversDirectory()) {}
CustomDriverEngine::~CustomDriverEngine() = default;

void CustomDriverEngine::SetDirectory(const std::wstring& dir) {
    std::lock_guard<std::mutex> lock(mutex_);
    dir_ = dir;
}

bool CustomDriverEngine::HasEnabledDrivers() const {
    std::lock_guard<std::mutex> lock(mutex_);
    for (const auto& d : drivers_) {
        if (d->enabled) return true;
    }
    return false;
}

void CustomDriverEngine::ResetBackoff() {
    std::lock_guard<std::mutex> lock(mutex_);
    for (auto& kv : states_) {
        kv.second.consecutiveFailures = 0;
        kv.second.nextTryTick = 0;
    }
}

void CustomDriverEngine::Reload() {
    std::wstring dir;
    {
        std::lock_guard<std::mutex> lock(mutex_);
        dir = dir_;
    }

    std::vector<std::shared_ptr<CustomDriverDef>> loaded;
    if (!dir.empty()) {
        std::vector<std::wstring> files;
        WIN32_FIND_DATAW fd{};
        HANDLE hFind = FindFirstFileW((dir + L"\\*.json").c_str(), &fd);
        if (hFind != INVALID_HANDLE_VALUE) {
            do {
                if ((fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) == 0) {
                    files.push_back(dir + L"\\" + fd.cFileName);
                }
            } while (FindNextFileW(hFind, &fd) && files.size() < kMaxDriverFiles);
            FindClose(hFind);
        }
        std::sort(files.begin(), files.end());

        std::set<std::string> seenIds;
        for (const auto& path : files) {
            std::string content, err;
            if (!ReadFileUtf8Limited(path, content, err)) continue;
            std::shared_ptr<CustomDriverDef> def;
            if (!ParseDriverJson(content, def, err)) continue;
            if (!seenIds.insert(def->id).second) continue;
            loaded.push_back(std::move(def));
            if (loaded.size() >= kMaxDriverFiles) break;
        }
    }

    std::lock_guard<std::mutex> lock(mutex_);
    drivers_ = std::move(loaded);
    states_.clear();
}

void CustomDriverEngine::ApplyToSnapshot(DevicePollSnapshot& snapshot,
                                         const std::vector<HidColl>& colls,
                                         std::uint64_t nowTick,
                                         const std::string& nowUtc) {
    std::vector<std::shared_ptr<CustomDriverDef>> defs;
    {
        std::lock_guard<std::mutex> lock(mutex_);
        defs = drivers_;
    }
    if (defs.empty()) return;

    std::set<std::pair<USHORT, USHORT>> builtInProducts;
    for (const auto& d : snapshot.devices) {
        if (d.vid != 0 && d.pid != 0)
            builtInProducts.insert({ d.vid, d.pid });
    }

    std::set<std::pair<USHORT, USHORT>> presentProducts;
    for (const auto& c : colls) {
        if (c.vid != 0 && c.pid != 0)
            presentProducts.insert({ c.vid, c.pid });
    }

    std::set<std::pair<USHORT, USHORT>> overriddenProducts;

    for (const auto& def : defs) {
        if (!def->enabled) continue;

        std::map<USHORT, std::vector<const HidColl*>> byPid;
        for (const auto& c : colls) {
            if (!CollectionMatches(*def, c)) continue;
            if (IsProductBootloader(colls, c.vid, c.pid)) continue;
            if (!def->overrideBuiltin && autodetect::NeverProbe(c.vid, c.pid)) continue;
            byPid[c.pid].push_back(&c);
        }

        for (const auto& kv : byPid) {
            const USHORT pid = kv.first;
            if (!def->overrideBuiltin && builtInProducts.count({ def->vid, pid }))
                continue;

            const std::wstring key = MakeCustomKey(*def, def->vid, pid);
            CustomDriverState st;
            {
                std::lock_guard<std::mutex> lock(mutex_);
                st = states_[key];
            }

            bool answered = false;
            DeviceStatus status;
            if (nowTick >= st.nextTryTick) {
                for (const HidColl* cp : kv.second) {
                    status = DeviceStatus{};
                    status.key = key;
                    status.name = def->name;
                    status.via = def->via;
                    status.kind = def->kind;
                    status.vid = def->vid;
                    status.pid = pid;
                    status.connected = true;
                    status.transportId = cp->transportId;
                    status.reportTick = nowTick;
                    status.reportUtc = nowUtc;

                    bool ok = (def->mode == "family")
                                  ? ReadFamily(def->family, *cp, status)
                                  : ReadHidQuery(def->query, *cp, status);
                    if (ok && (status.percent >= 0 || status.asleep || !status.connected)) {
                        answered = true;
                        break;
                    }
                }

                if (answered) {
                    st.consecutiveFailures = 0;
                    st.nextTryTick = 0;
                    if (status.percent >= 0) {
                        st.hasLastValid = true;
                        st.lastValid = status;
                        st.lastValidTick = nowTick;
                        st.lastValidUtc = nowUtc;
                    }
                    if (def->overrideBuiltin) overriddenProducts.insert({ def->vid, pid });
                    snapshot.devices.push_back(status);
                } else {
                    st.consecutiveFailures++;
                    if (st.consecutiveFailures >= kFailureBackoffThreshold) {
                        st.nextTryTick = nowTick + kBackoffIntervalMs;
                    }
                    if (st.hasLastValid && (nowTick - st.lastValidTick) <= kLastKnownGraceMs) {
                        DeviceStatus cached = st.lastValid;
                        cached.outcome = BatteryOutcome::Cached;
                        cached.asleep = true;
                        cached.reportTick = st.lastValidTick;
                        cached.reportUtc = st.lastValidUtc;
                        if (def->overrideBuiltin) overriddenProducts.insert({ def->vid, pid });
                        snapshot.devices.push_back(cached);
                    }
                }

                std::lock_guard<std::mutex> lock(mutex_);
                states_[key] = st;
            } else if (st.hasLastValid && (nowTick - st.lastValidTick) <= kLastKnownGraceMs) {
                DeviceStatus cached = st.lastValid;
                cached.outcome = BatteryOutcome::Cached;
                cached.asleep = true;
                cached.reportTick = st.lastValidTick;
                cached.reportUtc = st.lastValidUtc;
                if (def->overrideBuiltin) overriddenProducts.insert({ def->vid, pid });
                snapshot.devices.push_back(cached);
            }
        }
    }

    if (!overriddenProducts.empty()) {
        snapshot.devices.erase(
            std::remove_if(snapshot.devices.begin(), snapshot.devices.end(), [&](const DeviceStatus& d) {
                if (d.key.rfind(L"custom:", 0) == 0) return false;
                return overriddenProducts.count({ d.vid, d.pid }) > 0;
            }),
            snapshot.devices.end());
    }

    // Prune last_known cache for unplugged products.
    std::lock_guard<std::mutex> lock(mutex_);
    for (auto it = states_.begin(); it != states_.end();) {
        if (!it->second.hasLastValid || presentProducts.count({ it->second.lastValid.vid, it->second.lastValid.pid }) == 0) {
            if (!it->second.hasLastValid && it->second.consecutiveFailures == 0)
                ++it;
            else if (it->second.hasLastValid)
                it = states_.erase(it);
            else
                ++it;
        } else {
            ++it;
        }
    }
}

std::string CustomDriverEngine::TestSingleFileJson(const std::wstring& filePath) {
    std::string content, err;
    if (!ReadFileUtf8Limited(filePath, content, err)) {
        return "{\"ok\":false,\"matchedCollections\":0,\"device\":null,\"error\":\"" + EscapeJson(err) + "\"}\n";
    }

    std::shared_ptr<CustomDriverDef> def;
    if (!ParseDriverJson(content, def, err)) {
        return "{\"ok\":false,\"matchedCollections\":0,\"device\":null,\"error\":\"" + EscapeJson(err) + "\"}\n";
    }

    auto colls = EnumHid();
    std::vector<HidColl> matched;
    bool blockedProtected = false;
    for (const auto& c : colls) {
        if (!CollectionMatches(*def, c)) continue;
        if (IsProductBootloader(colls, c.vid, c.pid)) {
            blockedProtected = true;
            continue;
        }
        if (!def->overrideBuiltin && autodetect::NeverProbe(c.vid, c.pid)) {
            blockedProtected = true;
            continue;
        }
        matched.push_back(c);
    }

    if (matched.empty()) {
        std::string msg = blockedProtected
                              ? "Thiết bị nằm trong danh sách bảo vệ (bootloader / NeverProbe). Bật overrideBuiltin nếu bạn chắc chắn."
                              : "Không tìm thấy thiết bị HID nào khớp với VID:PID / layout.";
        return "{\"ok\":false,\"matchedCollections\":0,\"device\":null,\"error\":\"" + EscapeJson(msg) + "\"}\n";
    }

    for (const auto& c : matched) {
        DeviceStatus status;
        status.key = MakeCustomKey(*def, c.vid, c.pid);
        status.name = def->name;
        status.via = def->via;
        status.kind = def->kind;
        status.vid = c.vid;
        status.pid = c.pid;
        status.connected = true;

        bool ok = (def->mode == "family")
                      ? ReadFamily(def->family, c, status)
                      : ReadHidQuery(def->query, c, status);
        if (ok && (status.percent >= 0 || status.asleep)) {
            std::ostringstream oss;
            oss << "{\"ok\":true,\"matchedCollections\":" << matched.size()
                << ",\"device\":{\"key\":\"" << EscapeJson(WideToUtf8(status.key))
                << "\",\"name\":\"" << EscapeJson(WideToUtf8(status.name))
                << "\",\"kind\":\"" << KindIdStr(status.kind)
                << "\",\"percent\":" << status.percent
                << ",\"charging\":" << (status.charging ? "true" : "false")
                << ",\"chargeKnown\":" << (status.chargeKnown ? "true" : "false")
                << ",\"asleep\":" << (status.asleep ? "true" : "false")
                << "},\"error\":null}\n";
            return oss.str();
        }
    }

    return "{\"ok\":false,\"matchedCollections\":" + std::to_string(matched.size()) +
           ",\"device\":null,\"error\":\"Thiết bị đã khớp nhưng không phản hồi dữ liệu pin hợp lệ.\"}\n";
}

std::string RunSelfTestJson() {
    auto fail = [](const char* msg) {
        return std::string("{\"ok\":false,\"error\":\"") + EscapeJson(msg) + "\"}\n";
    };

    // 1. Family mode layout guard cannot be bypassed by specifying a single optional field
    {
        std::shared_ptr<CustomDriverDef> def;
        std::string err;
        const std::string json =
            "{\"schemaVersion\":1,\"id\":\"narrow\",\"name\":\"Narrow\",\"kind\":\"mouse\","
            "\"match\":{\"vid\":\"0x3554\",\"pids\":[\"0xF51A\"],\"usagePage\":\"0x0001\"},"
            "\"mode\":\"family\",\"family\":\"compx\"}";
        if (!ParseDriverJson(json, def, err)) return fail("parse narrow failed");

        HidColl wrong{};
        wrong.vid = 0x3554; wrong.pid = 0xF51A;
        wrong.caps.UsagePage = 0x0001; wrong.caps.Usage = 0x0002;
        wrong.caps.InputReportByteLength = 17; wrong.caps.OutputReportByteLength = 17;
        if (CollectionMatches(*def, wrong)) return fail("family layout guard bypassed");
    }

    // 2. Sibling collection bootloader check catches composite bootloader on another interface
    {
        HidColl iface0{}, iface1{};
        iface0.vid = 0x1234; iface0.pid = 0x5678; iface0.product = L"Foo Bootloader";
        iface1.vid = 0x1234; iface1.pid = 0x5678; iface1.product = L"";
        if (!IsProductBootloader({ iface0, iface1 }, 0x1234, 0x5678))
            return fail("sibling bootloader detection failed");
    }

    // 3. Unscaled raw value > 100 must be rejected (never clamped to 100)
    {
        ResponseRule r;
        r.percentByte = 1;
        DeviceStatus st;
        if (ExtractResponse({ 0xAA, 150 }, r, false, st))
            return fail("unscaled raw > 100 was not rejected");
        if (!ExtractResponse({ 0xAA, 84 }, r, false, st) || st.percent != 84)
            return fail("valid percent 84 failed");
    }

    // 4. UTF-16 name length check accepts Vietnamese name > 80 UTF-8 bytes but <= 80 chars, and truncates via safely
    {
        std::shared_ptr<CustomDriverDef> def;
        std::string err;
        // "Chuột " (8 UTF-8 bytes, 6 UTF-16 chars) * 12 = 72 chars, 96 UTF-8 bytes
        std::string vnName;
        for (int i = 0; i < 12; ++i) vnName += "Chu\xE1\xBB\x99t ";
        const std::string json =
            "{\"schemaVersion\":1,\"id\":\"vn-test\",\"name\":\"" + vnName + "\",\"via\":\"" + vnName + "\","
            "\"kind\":\"mouse\",\"match\":{\"vid\":\"0x3554\",\"pids\":[\"0xF51A\"]},\"mode\":\"family\",\"family\":\"compx\"}";
        if (!ParseDriverJson(json, def, err)) return fail("vietnamese name rejected");
        if (def->via.size() > 40) return fail("via truncation failed");
    }

    // 5. NeverProbe gate blocks 045E:0B12
    if (!autodetect::NeverProbe(0x045E, 0x0B12)) return fail("NeverProbe sanity failed");

    return "{\"ok\":true,\"error\":null}\n";
}

}  // namespace custom_drivers

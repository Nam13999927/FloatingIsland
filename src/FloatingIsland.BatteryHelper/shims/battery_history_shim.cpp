// Minimal headless shim satisfying upstream devices.cpp without pulling in history persistence or Win32 UI.
#include "battery_history.h"

namespace battery_history {

const std::set<std::wstring>& KeysAtStartup() {
    static const std::set<std::wstring> kEmpty;
    return kEmpty;
}

}  // namespace battery_history

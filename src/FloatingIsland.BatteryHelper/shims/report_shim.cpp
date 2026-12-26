// Minimal headless shim satisfying upstream devices.cpp DumpHidCollections() without WinHTTP or report UI.
#include "report.h"

namespace report {

std::wstring DumpExtras() {
    return L"";
}

}  // namespace report

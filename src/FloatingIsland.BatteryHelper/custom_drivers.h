#pragma once

#include <cstdint>
#include <mutex>
#include <string>
#include <unordered_map>
#include <vector>

#include "devices.h"
#include "hid.h"

namespace custom_drivers {

struct CustomDriverState {
    int consecutiveFailures = 0;
    std::uint64_t nextTryTick = 0;
    bool hasLastValid = false;
    DeviceStatus lastValid;
    std::uint64_t lastValidTick = 0;
    std::string lastValidUtc;
};

struct CustomDriverDef;

class CustomDriverEngine {
public:
    CustomDriverEngine();
    ~CustomDriverEngine();

    void SetDirectory(const std::wstring& dir);
    void Reload();
    void ResetBackoff();
    bool HasEnabledDrivers() const;

    void ApplyToSnapshot(DevicePollSnapshot& snapshot,
                         const std::vector<HidColl>& colls,
                         std::uint64_t nowTick,
                         const std::string& nowUtc);

    std::string TestSingleFileJson(const std::wstring& filePath);

private:
    mutable std::mutex mutex_;
    std::wstring dir_;
    std::vector<std::shared_ptr<CustomDriverDef>> drivers_;
    std::unordered_map<std::wstring, CustomDriverState> states_;
};

std::wstring DefaultCustomDriversDirectory();
std::string RunSelfTestJson();

}  // namespace custom_drivers

// SPDX-License-Identifier: GPL-2.0-or-later
// Z-Passage contribution by Zele-Tech (2026); notice added 2026-12-02.
// GPL-2.0-or-later
#pragma once
#include <string>
#include <vector>
#include <cstdint>
namespace plc {
// RGB24, no overlays. Returns empty on invalid or black frame.
std::vector<uint8_t> encodePreview(const std::vector<uint8_t>& rgb, unsigned w, unsigned h);
// Same-directory atomic replacement; previous preview survives failure.
bool replacePreview(const std::string& path, const std::vector<uint8_t>& png);
}

// SPDX-License-Identifier: GPL-2.0-or-later
// Z-Passage contribution by Zele-Tech (2026); notice added 2026-12-02.
// GPL-2.0-or-later. Presentation only; never changes retry deadlines.
#pragma once
namespace plc {
inline double retryPaintFraction(double fraction, int seconds)
{
  const int steps = (seconds == 5 || seconds == 10 ? seconds : 2) * 20;
  if (!(fraction > 0)) return 0;
  if (fraction >= 1) return 1;
  return static_cast<double>(static_cast<int>(fraction * steps)) / steps;
}
}

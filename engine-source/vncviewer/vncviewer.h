// Modified for Z-Passage by Zele-Tech; this notice added 2026-12-02.
// Prior changes: patches 0001-0024; see FORK_CHANGES.md for archived patch dates.
/* Copyright 2011 Pierre Ossman <ossman@cendio.se> for Cendio AB
 * 
 * This is free software; you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation; either version 2 of the License, or
 * (at your option) any later version.
 * 
 * This software is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 * You should have received a copy of the GNU General Public License
 * along with this software; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307,
 * USA.
 */

#ifndef __VNCVIEWER_H__
#define __VNCVIEWER_H__

#include "PlcConnectionText.h"

#define VNCSERVERNAMELEN 256

void abort_vncviewer(const char *error, ...)
  __attribute__((__format__ (__printf__, 1, 2)));
void abort_connection(const char *error, ...)
  __attribute__((__format__ (__printf__, 1, 2)));
void abort_connection_with_unexpected_error(const std::exception &);

void disconnect();
void connection_lost(const char* reason, plc::LossReason kind = plc::LossReason::Transport);
bool should_disconnect();
void plc_auth_failed();
bool toggle_plc_retry();
void plc_retry_now();
void plc_retry_succeeded();

void about_vncviewer();

#endif

// SPDX-License-Identifier: GPL-2.0-or-later
// Z-Passage contribution by Zele-Tech (2026); notice added 2026-12-02.
// GPL-2.0-or-later. Local, branded PLC credential prompt.
#pragma once
#include <FL/Fl.H>
#include <FL/Fl_Window.H>
#include <FL/Fl_Box.H>
#include <FL/Fl_Input.H>
#include <FL/Fl_Check_Button.H>
#include <FL/Fl_Return_Button.H>
#include <FL/Fl_Button.H>
#include "PlcAuthText.h"
#include "PlcAuthWin.h"
#include "PlcWindowAppearance.h"
#include "vncviewer.h"
#include <rfb/Exception.h>
namespace plc {
inline Fl_Color authColor(COLORREF color) { return fl_rgb_color(GetRValue(color),GetGValue(color),GetBValue(color)); }
inline bool promptPassword(bool secure, std::string* user, std::string& password, bool allowSave, bool editing=false) {
  auto lang=plcLanguage.getValueStr();
  auto t=[&](AuthText key){ return authText(lang,key); };
  const bool dark=darkAppearance(plcWindowTheme.getValueStr());
  HIGHCONTRASTW hc={}; hc.cbSize=sizeof(hc);
  const bool high=SystemParametersInfoW(SPI_GETHIGHCONTRAST,sizeof(hc),&hc,0) && (hc.dwFlags&HCF_HIGHCONTRASTON);
  const Fl_Color bg=high?authColor(GetSysColor(COLOR_WINDOW)):dark?fl_rgb_color(32,32,32):fl_rgb_color(249,249,249);
  const Fl_Color fg=high?authColor(GetSysColor(COLOR_WINDOWTEXT)):dark?FL_WHITE:fl_rgb_color(25,30,34);
  const Fl_Color field=high?bg:dark?fl_rgb_color(45,54,60):FL_WHITE;
  const Fl_Color button=high?authColor(GetSysColor(COLOR_BTNFACE)):dark?fl_rgb_color(48,59,64):fl_rgb_color(229,233,235);
  const Fl_Color buttonText=high?authColor(GetSysColor(COLOR_BTNTEXT)):fg;
  const auto accentColor=high?GetSysColor(COLOR_HIGHLIGHT):appearanceAccent();
  const Fl_Color accent=authColor(accentColor);
  const Fl_Color accentText=authColor(high?GetSysColor(COLOR_HIGHLIGHTTEXT):appearanceAccentText(accentColor));
  Fl_Window win(530,user?365:315,"Z-Passage");
  win.color(bg); win.set_modal();
  Fl_Box title(24,16,482,32,t(editing?AuthText::Edit:AuthText::Title)); title.align(FL_ALIGN_LEFT|FL_ALIGN_INSIDE); title.labelsize(22); title.labelfont(FL_HELVETICA_BOLD); title.labelcolor(fg);
  Fl_Box profile(24,52,482,26); profile.copy_label(plcProfileName.getValueStr().c_str()); profile.align(FL_ALIGN_LEFT|FL_ALIGN_INSIDE|FL_ALIGN_CLIP); profile.labelcolor(fg);
  Fl_Box security(24,80,482,24,t(secure?AuthText::Secure:AuthText::Insecure)); security.align(FL_ALIGN_LEFT|FL_ALIGN_INSIDE); security.labelcolor(fg);
  int y=112;
  Fl_Input username(24,y+20,482,32,t(AuthText::Username)); username.align(FL_ALIGN_TOP_LEFT); username.color(field); username.textcolor(fg); username.labelcolor(fg); username.cursor_color(fg); username.maximum_size(1024);
  if(user) y+=60; else username.hide();
  Fl_Input input(24,y+20,482,34,t(AuthText::Password)); input.type(FL_SECRET_INPUT); input.maximum_size(1024); input.color(field); input.textcolor(fg); input.labelcolor(fg); input.cursor_color(fg); input.align(FL_ALIGN_TOP_LEFT);
  Fl_Check_Button reveal(24,y+60,482,26,t(AuthText::Reveal)); reveal.labelcolor(fg); reveal.color(field); reveal.selection_color(accent);
  reveal.callback([](Fl_Widget* w,void* data){ auto* in=static_cast<Fl_Input*>(data); in->type(static_cast<Fl_Check_Button*>(w)->value()?FL_NORMAL_INPUT:FL_SECRET_INPUT); in->redraw(); },&input);
  Fl_Check_Button save(24,y+90,482,26,t(AuthText::Save)); save.labelcolor(fg); save.color(field); save.selection_color(accent); save.value(editing && allowSave ? 1 : 0);
  Fl_Box session(24,y+90,482,26,t(AuthText::UserSession)); session.align(FL_ALIGN_LEFT|FL_ALIGN_INSIDE|FL_ALIGN_WRAP); session.labelcolor(fg);
  if(user) save.hide(); else session.hide();
  if(!allowSave && !user) save.deactivate();
  bool accepted=false;
  Fl_Button cancel(24,win.h()-52,235,34,t(AuthText::Cancel)); cancel.box(FL_FLAT_BOX); cancel.color(button); cancel.labelcolor(buttonText); cancel.shortcut(FL_Escape);
  Fl_Return_Button connect(271,win.h()-52,235,34,t(AuthText::Connect)); connect.box(FL_FLAT_BOX); connect.color(accent); connect.labelcolor(accentText);
  cancel.callback([](Fl_Widget* w,void*){ w->window()->hide(); });
  win.callback([](Fl_Widget* w,void*){ w->hide(); });
  connect.callback([](Fl_Widget* w,void* p){ *static_cast<bool*>(p)=true; w->window()->hide(); },&accepted);
  win.end(); win.show(); if(user) username.take_focus(); else input.take_focus();
  while(win.shown() && !should_disconnect()) Fl::wait(0.1);
  win.hide();
  if(!accepted || should_disconnect()) { input.value(""); throw rfb::auth_cancelled(); }
  if(user) *user=username.value();
  password=input.value(); input.type(FL_SECRET_INPUT); input.value("");
  return allowSave && !user && save.value() && !password.empty();
}
}

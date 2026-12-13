# Initial cache for TigerVNC's legacy FindFLTK module on MSYS2 Windows.
# FLTK 1.3's installed FLTKConfig.cmake is NOT a build tree. FindFLTK's
# build-tree branch calls load_cache(FLTK_DIR), which fails on this package.
# Force its supported manual include/library branch with exact import libs.
if(NOT DEFINED PLC_FLTK_PREFIX OR PLC_FLTK_PREFIX STREQUAL "")
  message(FATAL_ERROR "PLC_FLTK_PREFIX must name the selected MSYS2 target prefix")
endif()
file(TO_CMAKE_PATH "${PLC_FLTK_PREFIX}" _plc_fltk_prefix)
foreach(_rel IN ITEMS include/FL/Fl.H lib/libfltk.dll.a lib/libfltk_images.dll.a)
  if(NOT EXISTS "${_plc_fltk_prefix}/${_rel}")
    message(FATAL_ERROR "FLTK 1.3 target package incomplete: ${_plc_fltk_prefix}/${_rel}")
  endif()
endforeach()
# Both hints point to headers, intentionally NOT share/fltk/FLTKConfig.cmake.
# The legacy module maps FLTK_INCLUDE_DIR to FLTK_DIR before discovery.
set(FLTK_DIR "${_plc_fltk_prefix}/include" CACHE PATH "Installed FLTK headers, not build tree" FORCE)
set(FLTK_INCLUDE_DIR "${_plc_fltk_prefix}/include" CACHE PATH "Installed FLTK headers" FORCE)
set(FLTK_BASE_LIBRARY "${_plc_fltk_prefix}/lib/libfltk.dll.a" CACHE FILEPATH "Target FLTK import library" FORCE)
set(FLTK_IMAGES_LIBRARY "${_plc_fltk_prefix}/lib/libfltk_images.dll.a" CACHE FILEPATH "Target FLTK images import library" FORCE)
message(STATUS "Z-Passage: using installed FLTK 1.3 headers and import libraries: ${_plc_fltk_prefix}")
unset(_rel)
unset(_plc_fltk_prefix)

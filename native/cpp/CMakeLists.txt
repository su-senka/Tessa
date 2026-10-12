cmake_minimum_required(VERSION 3.14)
project(tessa_cpp CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

# ---- Locate vendored voro++ source ------------------------------------------
# voro++ is vendored at native/cpp/third_party/voro/src/ alongside this file.
# Allow overriding with -DVORO_SRC_DIR=<path> if voro++ is installed elsewhere.
if(NOT DEFINED VORO_SRC_DIR)
    set(VORO_SRC_DIR "${CMAKE_CURRENT_SOURCE_DIR}/third_party/voro/src")
endif()

get_filename_component(VORO_SRC_DIR "${VORO_SRC_DIR}" ABSOLUTE)

if(NOT EXISTS "${VORO_SRC_DIR}/voro++.hh")
    message(FATAL_ERROR
        "voro++ headers not found at '${VORO_SRC_DIR}'.\n"
        "Pass -DVORO_SRC_DIR=<path> to locate them manually.")
endif()

message(STATUS "Using voro++ from: ${VORO_SRC_DIR}")

# Build voro++ as a static library using its bundled unity-build source.
# This avoids the old pattern of #including .cc files directly.
add_library(voropp STATIC "${VORO_SRC_DIR}/voro++.cc")
target_include_directories(voropp PUBLIC "${VORO_SRC_DIR}")
target_compile_options(voropp PRIVATE -O2 -Wall)

# ---- Feret ------------------------------------------------------------------
add_executable(Feret feret_full.cpp)
target_include_directories(Feret PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}")
target_link_libraries(Feret PRIVATE voropp)
target_compile_options(Feret PRIVATE -O2 -Wall)

# ---- Feret_tiny -------------------------------------------------------------
add_executable(Feret_tiny feret_bounded.cpp)
target_include_directories(Feret_tiny PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}")
target_link_libraries(Feret_tiny PRIVATE voropp)
target_compile_options(Feret_tiny PRIVATE -O2 -Wall)

# ---- Installation -----------------------------------------------------------
# Install into native/cpp/bin/ so Tessa.CppIntegration can discover them.
install(TARGETS Feret Feret_tiny
        RUNTIME DESTINATION "${CMAKE_CURRENT_SOURCE_DIR}/bin")


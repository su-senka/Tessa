cmake_minimum_required(VERSION 3.16)
project(tessa_native CXX)

# Normally driven by src/Tessa.Geometry/Tessa.Geometry.csproj during `dotnet build`.
# Standalone: cmake -S native -B native/build && cmake --build native/build

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_POSITION_INDEPENDENT_CODE ON)

# Packages must run without a compiler's runtime installed: link the C++ runtime
# statically (MSVC: no Visual C++ Redistributable needed; Linux: only glibc needed). This
# changes linking only, not code generation.
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")

if(NOT CMAKE_BUILD_TYPE AND NOT CMAKE_CONFIGURATION_TYPES)
    set(CMAKE_BUILD_TYPE Release)
endif()

# The numerical results are pinned by regression tests. Keep these flags stable:
# -O2 matches the build that produced the reference data, and that build let Clang fuse
# multiply-adds within expressions (-ffp-contract=on, Clang's default). Turning contraction
# off changes results in the last bit, so it is pinned explicitly here. Other compilers
# use their own default, so results there may differ at the 1e-15 level.
if(MSVC)
    set(TESSA_NATIVE_FLAGS /O2 /fp:precise /W3)
elseif(CMAKE_CXX_COMPILER_ID MATCHES "Clang")
    set(TESSA_NATIVE_FLAGS -O2 -ffp-contract=on -Wall)
else()
    set(TESSA_NATIVE_FLAGS -O2 -Wall)
endif()

# ---- voro++ (vendored, unity build) -----------------------------------------
set(VORO_SRC_DIR "${CMAKE_CURRENT_SOURCE_DIR}/third_party/voro/src")
add_library(voropp STATIC "${VORO_SRC_DIR}/voro++.cc")
target_include_directories(voropp PUBLIC "${VORO_SRC_DIR}")
# Report fatal voro++ errors as exceptions instead of exiting the host process.
target_compile_definitions(voropp PUBLIC VOROPP_THROW_ON_FATAL)
target_compile_options(voropp PRIVATE ${TESSA_NATIVE_FLAGS})
if(NOT MSVC)
    # Upstream code; silence its sprintf deprecation warnings.
    target_compile_options(voropp PRIVATE -Wno-deprecated-declarations)
endif()

# ---- tessa_voro shared library -----------------------------------------------
add_library(tessa_voro SHARED tessa_voro/src/tessa_voro.cpp)
target_include_directories(tessa_voro PUBLIC "${CMAKE_CURRENT_SOURCE_DIR}/tessa_voro/include")
target_link_libraries(tessa_voro PRIVATE voropp)
target_compile_definitions(tessa_voro PRIVATE TESSA_VORO_BUILDING)
target_compile_options(tessa_voro PRIVATE ${TESSA_NATIVE_FLAGS})
if(CMAKE_SYSTEM_NAME STREQUAL "Linux")
    target_link_options(tessa_voro PRIVATE -static-libstdc++ -static-libgcc)
endif()
set_target_properties(tessa_voro PROPERTIES
    CXX_VISIBILITY_PRESET hidden
    VISIBILITY_INLINES_HIDDEN ON
    # Put the library in the build directory root on every generator/platform.
    LIBRARY_OUTPUT_DIRECTORY "${CMAKE_BINARY_DIR}"
    RUNTIME_OUTPUT_DIRECTORY "${CMAKE_BINARY_DIR}"
    LIBRARY_OUTPUT_DIRECTORY_RELEASE "${CMAKE_BINARY_DIR}"
    RUNTIME_OUTPUT_DIRECTORY_RELEASE "${CMAKE_BINARY_DIR}"
    LIBRARY_OUTPUT_DIRECTORY_DEBUG "${CMAKE_BINARY_DIR}"
    RUNTIME_OUTPUT_DIRECTORY_DEBUG "${CMAKE_BINARY_DIR}")

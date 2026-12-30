"""Exercise generated ctypes declarations against a published LineIndex."""
import ctypes as c
import os
import sys
import tempfile
from pathlib import Path


class Buffer(c.Structure):
    _fields_ = [("data", c.c_void_p), ("length", c.c_size_t)]


lib = c.CDLL(sys.argv[1])
declarations = Path(sys.argv[2])
exec(compile(declarations.read_text(), str(declarations), "exec"))
major, minor, patch = (c.c_int32(-1) for _ in range(3))
error = c.c_void_p(123)
status = lib.lines_abi_version(c.byref(major), c.byref(minor), c.byref(patch), c.byref(error))
assert status == 0 and error.value is None
assert (major.value, minor.value, patch.value) == tuple(map(int, sys.argv[3].split(".")))
print("ABI", sys.argv[3], "OK")

# Fixture setup and cleanup still use the independent C API.
handle = c.c_void_p
out = c.POINTER(handle)
lib.lines_file_open.argtypes = [c.c_char_p, c.c_size_t, handle, out, out]
lib.lines_free.argtypes = [handle, out]
lib.lines_buffer_free.argtypes = [c.POINTER(Buffer), out]
lib.lines_live_handles.argtypes = [c.POINTER(c.c_int32), out]
lib.lines_error_message.argtypes = [handle, c.POINTER(Buffer), out]


def live():
    count = c.c_int32(-1)
    assert lib.lines_live_handles(c.byref(count), None) == 0
    return count.value


def decode(buffer, release):
    try:
        return c.string_at(buffer.data, buffer.length).decode("utf-8")
    finally:
        assert release(c.byref(buffer), None) == 0
        assert not buffer.data and not buffer.length


assert live() == 0
with tempfile.TemporaryDirectory() as folder:
    path = Path(folder) / "input.txt"
    path.write_bytes("one\x00two café\n".encode())
    name = os.fsencode(path)
    file = handle()
    assert lib.lines_file_open(name, len(name), None, c.byref(file), None) == 0
    try:
        result = Buffer()
        assert lib.lines_file_get_line(file, 1, c.byref(result), c.byref(error)) == 0
        assert not error.value
        assert decode(result, lines_file_get_line_result_release) == "one\x00two café"
        assert lib.lines_file_get_line(file, 42, c.byref(result), c.byref(error)) != 0
        assert error.value and not result.data
        try:
            message = Buffer()
            assert lib.lines_error_message(error, c.byref(message), None) == 0
            assert decode(message, lib.lines_buffer_free)
        finally:
            assert lines_file_get_line_error_release(error, None) == 0
    finally:
        assert lib.lines_free(file, None) == 0
assert live() == 0
print("Embedded zero, UTF-8, error and cleanup OK")

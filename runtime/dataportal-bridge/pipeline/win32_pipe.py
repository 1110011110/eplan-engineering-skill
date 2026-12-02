"""Local Win32 transport for the in-process, same-user Data Portal add-in."""
from __future__ import annotations

import ctypes
from ctypes import wintypes as w
import json
import os
from pathlib import PureWindowsPath
import re
import time


class Overlapped(ctypes.Structure):
    _fields_ = [
        ("Internal", ctypes.c_size_t), ("InternalHigh", ctypes.c_size_t),
        ("Offset", w.DWORD), ("OffsetHigh", w.DWORD), ("hEvent", w.HANDLE),
    ]


class ProcessEntry(ctypes.Structure):
    _fields_ = [
        ("dwSize", w.DWORD), ("cntUsage", w.DWORD), ("th32ProcessID", w.DWORD),
        ("th32DefaultHeapID", ctypes.c_size_t), ("th32ModuleID", w.DWORD),
        ("cntThreads", w.DWORD), ("th32ParentProcessID", w.DWORD),
        ("pcPriClassBase", w.LONG), ("dwFlags", w.DWORD), ("szExeFile", w.WCHAR * 260),
    ]


class Win32:
    INFINITE = 0xFFFFFFFF
    INVALID_HANDLE = ctypes.c_void_p(-1).value
    IO_PENDING = 997

    def __init__(self):
        if os.name != "nt":
            raise OSError("EPLAN named pipes require Windows")
        self.kernel = ctypes.WinDLL("kernel32", use_last_error=True)
        self.CreateFileW = self.bind("CreateFileW", w.HANDLE, w.LPCWSTR, w.DWORD, w.DWORD,
                                     w.LPVOID, w.DWORD, w.DWORD, w.HANDLE)
        self.WaitNamedPipeW = self.bind("WaitNamedPipeW", w.BOOL, w.LPCWSTR, w.DWORD)
        self.GetNamedPipeServerProcessId = self.bind("GetNamedPipeServerProcessId", w.BOOL, w.HANDLE, w.LPDWORD)
        self.CloseHandle = self.bind("CloseHandle", w.BOOL, w.HANDLE)
        self.CreateEventW = self.bind("CreateEventW", w.HANDLE, w.LPVOID, w.BOOL, w.BOOL, w.LPCWSTR)
        self.WaitForSingleObject = self.bind("WaitForSingleObject", w.DWORD, w.HANDLE, w.DWORD)
        self.GetOverlappedResult = self.bind("GetOverlappedResult", w.BOOL, w.HANDLE, ctypes.POINTER(Overlapped), w.LPDWORD, w.BOOL)
        self.CancelIoEx = self.bind("CancelIoEx", w.BOOL, w.HANDLE, ctypes.POINTER(Overlapped))
        for name in ("ReadFile", "WriteFile"):
            setattr(self, name, self.bind(name, w.BOOL, w.HANDLE, w.LPVOID, w.DWORD,
                                          w.LPDWORD, ctypes.POINTER(Overlapped)))
        self.CreateToolhelp32Snapshot = self.bind("CreateToolhelp32Snapshot", w.HANDLE, w.DWORD, w.DWORD)
        self.Process32FirstW = self.bind("Process32FirstW", w.BOOL, w.HANDLE, ctypes.POINTER(ProcessEntry))
        self.Process32NextW = self.bind("Process32NextW", w.BOOL, w.HANDLE, ctypes.POINTER(ProcessEntry))
        self.OpenProcess = self.bind("OpenProcess", w.HANDLE, w.DWORD, w.BOOL, w.DWORD)
        self.QueryFullProcessImageNameW = self.bind("QueryFullProcessImageNameW", w.BOOL, w.HANDLE,
                                                   w.DWORD, w.LPWSTR, w.LPDWORD)

    def bind(self, name, result, *arguments):
        function = getattr(self.kernel, name)
        function.restype = result
        function.argtypes = arguments
        return function

    def transfer(self, operation, pipe, buffer, size, deadline):
        remaining = self.INFINITE
        if deadline is not None:
            remaining = max(0, int((deadline - time.monotonic()) * 1000))
            if not remaining:
                raise TimeoutError("EPLAN bridge request timed out")
        event = self.CreateEventW(None, True, False, None)
        if not event:
            raise ctypes.WinError(ctypes.get_last_error())
        overlap = Overlapped(hEvent=event)
        actual = w.DWORD()
        try:
            if operation(pipe, buffer, size, ctypes.byref(actual), ctypes.byref(overlap)):
                return actual.value
            error = ctypes.get_last_error()
            if error != self.IO_PENDING:
                raise ctypes.WinError(error)
            wait = self.WaitForSingleObject(event, remaining)
            if wait != 0:
                # Complete cancellation before the buffer and OVERLAPPED go out of scope.
                error = ctypes.get_last_error()
                self.CancelIoEx(pipe, ctypes.byref(overlap))
                self.GetOverlappedResult(pipe, ctypes.byref(overlap), ctypes.byref(actual), True)
                if wait == 258:
                    raise TimeoutError("EPLAN bridge request timed out")
                raise ctypes.WinError(error)
            if not self.GetOverlappedResult(pipe, ctypes.byref(overlap), ctypes.byref(actual), False):
                raise ctypes.WinError(ctypes.get_last_error())
            return actual.value
        finally:
            self.CloseHandle(event)


def exchange(pid, request, *, timeout=None):
    if type(pid) is not int or not 0 < pid < 2**32:
        raise ValueError("Invalid EPLAN process ID")
    api = Win32()
    name = chr(92) * 2 + ".\\pipe\\EplanEngineering.DataPortal.2027." + str(pid)
    deadline = None if timeout is None else time.monotonic() + timeout
    connect_deadline = min(deadline, time.monotonic() + 3) if deadline is not None else time.monotonic() + 3
    while True:
        pipe = api.CreateFileW(name, 0xC0000000, 0, None, 3, 0x40000000, None)
        if pipe not in (None, api.INVALID_HANDLE):
            break
        code = ctypes.get_last_error()
        if code not in (2, 231):
            raise ctypes.WinError(code)
        remaining = max(0, int((connect_deadline - time.monotonic()) * 1000))
        if not remaining:
            raise TimeoutError("EPLAN bridge pipe was unavailable")
        if code == 2 or not api.WaitNamedPipeW(name, remaining):
            time.sleep(min(0.025, remaining / 1000))
    try:
        owner = w.ULONG()
        if not api.GetNamedPipeServerProcessId(pipe, ctypes.byref(owner)) or owner.value != pid:
            raise RuntimeError("EPLAN bridge pipe belongs to an unexpected process")
        payload = json.dumps(request, ensure_ascii=True, separators=(",", ":")).encode("ascii") + b"\n"
        sent = api.transfer(api.WriteFile, pipe, ctypes.create_string_buffer(payload), len(payload), deadline)
        if sent != len(payload):
            raise RuntimeError("EPLAN bridge request did not send completely")
        response = bytearray()
        chunk = ctypes.create_string_buffer(64 * 1024)
        while True:
            count = api.transfer(api.ReadFile, pipe, chunk, len(chunk), deadline)
            if not count:
                raise RuntimeError("EPLAN bridge closed before returning a result")
            line, newline, _ = chunk.raw[:count].partition(b"\n")
            response.extend(line)
            if newline:
                break
        result = json.loads(response.decode("utf-8"))
        if not isinstance(result, dict):
            raise ValueError("Unexpected EPLAN bridge response")
        return result
    finally:
        api.CloseHandle(pipe)


def eplan_processes():
    api = Win32()
    snapshot = api.CreateToolhelp32Snapshot(0x2, 0)
    if snapshot in (None, api.INVALID_HANDLE):
        raise ctypes.WinError(ctypes.get_last_error())
    try:
        entry = ProcessEntry(dwSize=ctypes.sizeof(ProcessEntry))
        available = api.Process32FirstW(snapshot, ctypes.byref(entry))
        while available:
            if entry.szExeFile.casefold() == "eplan.exe":
                process = api.OpenProcess(0x1000, False, entry.th32ProcessID)
                if process:
                    try:
                        path = ctypes.create_unicode_buffer(32768)
                        length = w.DWORD(len(path))
                        if api.QueryFullProcessImageNameW(process, 0, path, ctypes.byref(length)):
                            parts = PureWindowsPath(path.value).parts
                            if (len(parts) >= 4 and parts[-4].casefold() == "platform"
                                    and parts[-2].casefold() == "bin"
                                    and re.fullmatch(r"2027(?:\.[0-9]+)*", parts[-3])):
                                yield entry.th32ProcessID
                    finally:
                        api.CloseHandle(process)
            available = api.Process32NextW(snapshot, ctypes.byref(entry))
    finally:
        api.CloseHandle(snapshot)

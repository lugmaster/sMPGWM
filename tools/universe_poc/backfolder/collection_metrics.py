"""Optional OS memory measurements for offline collection jobs."""

import os
from pathlib import Path


def peak_memory_bytes(process=None):
    if os.name == "nt":
        import ctypes
        from ctypes import wintypes

        class Counters(ctypes.Structure):
            _fields_ = [("cb", wintypes.DWORD), ("faults", wintypes.DWORD),
                        *[(name, ctypes.c_size_t) for name in ("peak_working_set", "working_set", "peak_paged_pool",
                                                              "paged_pool", "peak_nonpaged_pool", "nonpaged_pool",
                                                              "pagefile", "peak_pagefile")]]

        counters = Counters()
        counters.cb = ctypes.sizeof(counters)
        query = ctypes.windll.psapi.GetProcessMemoryInfo
        query.argtypes = [wintypes.HANDLE, ctypes.POINTER(Counters), wintypes.DWORD]
        handle = int(process._handle) if process else -1
        if query(handle, ctypes.byref(counters), counters.cb):
            return counters.peak_working_set
    else:
        path = Path(f"/proc/{process.pid if process else os.getpid()}/status")
        if path.exists():
            for line in path.read_text().splitlines():
                if line.startswith("VmHWM:"):
                    return int(line.split()[1]) * 1024
    return None

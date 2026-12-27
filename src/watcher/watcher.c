#define UNICODE
#define _UNICODE
#define WIN32_LEAN_AND_MEAN

#include <windows.h>
#include <tlhelp32.h>
#include <stdio.h>
#include <stdarg.h>
#include <wchar.h>

#pragma comment(lib, "user32.lib")

#define WATCHER_MUTEX_NAME      L"Local\\PPTBoardWatcherSingleInstance"
#define WATCHER_EXIT_EVENT_NAME L"Local\\PPTBoardWatcherExitEvent"
#define OVERLAY_EXIT_EVENT_NAME L"Local\\PPTBoardOverlayExitEvent"
#define MAX_RESTARTS            3
#define POLL_MS                 500
#define LOG_RETENTION_DAYS      7

static wchar_t g_logDir[MAX_PATH];
static wchar_t g_overlayExe[MAX_PATH];
static wchar_t g_lastLogDate[16];

static void EnsureDirRecursive(const wchar_t* path) {
    wchar_t tmp[MAX_PATH];
    wcsncpy_s(tmp, MAX_PATH, path, _TRUNCATE);
    for (wchar_t* p = tmp + 3; *p; ++p) {
        if (*p == L'\\' || *p == L'/') {
            wchar_t ch = *p;
            *p = L'\0';
            CreateDirectoryW(tmp, NULL);
            *p = ch;
        }
    }
    CreateDirectoryW(tmp, NULL);
}

static void InitPaths(void) {
    DWORD n = GetEnvironmentVariableW(L"PPTBOARD_LOG_DIR", g_logDir, MAX_PATH);
    if (n == 0 || n >= MAX_PATH) {
        wchar_t localApp[MAX_PATH] = {0};
        if (GetEnvironmentVariableW(L"LOCALAPPDATA", localApp, MAX_PATH) > 0) {
            swprintf_s(g_logDir, MAX_PATH, L"%s\\PPTBoard\\logs", localApp);
        } else {
            wcscpy_s(g_logDir, MAX_PATH, L".\\logs");
        }
    }
    EnsureDirRecursive(g_logDir);

    n = GetEnvironmentVariableW(L"PPTBOARD_WATCH_EXE", g_overlayExe, MAX_PATH);
    if (n == 0 || n >= MAX_PATH) {
        wchar_t selfPath[MAX_PATH] = {0};
        GetModuleFileNameW(NULL, selfPath, MAX_PATH);
        wchar_t* slash = wcsrchr(selfPath, L'\\');
        if (slash) {
            *(slash + 1) = L'\0';
            swprintf_s(g_overlayExe, MAX_PATH, L"%sPPTBoard.exe", selfPath);
        } else {
            wcscpy_s(g_overlayExe, MAX_PATH, L"PPTBoard.exe");
        }
    }
}

static void PruneOldLogs(void) {
    wchar_t pattern[MAX_PATH];
    swprintf_s(pattern, MAX_PATH, L"%s\\watcher-*.log", g_logDir);

    FILETIME nowFt;
    GetSystemTimeAsFileTime(&nowFt);
    ULARGE_INTEGER nowUi;
    nowUi.LowPart = nowFt.dwLowDateTime;
    nowUi.HighPart = nowFt.dwHighDateTime;
    const ULONGLONG maxAge = (ULONGLONG)LOG_RETENTION_DAYS * 24ULL * 3600ULL * 10000000ULL;

    WIN32_FIND_DATAW fd;
    HANDLE hFind = FindFirstFileW(pattern, &fd);
    if (hFind == INVALID_HANDLE_VALUE) return;

    do {
        if (fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) continue;
        ULARGE_INTEGER fileUi;
        fileUi.LowPart = fd.ftLastWriteTime.dwLowDateTime;
        fileUi.HighPart = fd.ftLastWriteTime.dwHighDateTime;
        if (nowUi.QuadPart > fileUi.QuadPart && (nowUi.QuadPart - fileUi.QuadPart) > maxAge) {
            wchar_t full[MAX_PATH];
            swprintf_s(full, MAX_PATH, L"%s\\%s", g_logDir, fd.cFileName);
            DeleteFileW(full);
        }
    } while (FindNextFileW(hFind, &fd));

    FindClose(hFind);
}

static void LogMsg(const wchar_t* fmt, ...) {
    SYSTEMTIME st;
    GetLocalTime(&st);

    wchar_t dateBuf[16];
    swprintf_s(dateBuf, 16, L"%04d%02d%02d", st.wYear, st.wMonth, st.wDay);
    if (wcscmp(dateBuf, g_lastLogDate) != 0) {
        wcscpy_s(g_lastLogDate, 16, dateBuf);
        PruneOldLogs();
    }

    wchar_t logFile[MAX_PATH];
    swprintf_s(logFile, MAX_PATH, L"%s\\watcher-%s.log", g_logDir, dateBuf);

    wchar_t msg[1024];
    va_list args;
    va_start(args, fmt);
    vswprintf_s(msg, 1024, fmt, args);
    va_end(args);

    wchar_t line[1200];
    swprintf_s(line, 1200, L"%04d-%02d-%02d %02d:%02d:%02d.%03d %s\r\n",
        st.wYear, st.wMonth, st.wDay, st.wHour, st.wMinute, st.wSecond, st.wMilliseconds, msg);

    HANDLE hFile = CreateFileW(logFile, FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE,
        NULL, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (hFile != INVALID_HANDLE_VALUE) {
        char utf8[2400];
        int bytes = WideCharToMultiByte(CP_UTF8, 0, line, -1, utf8, sizeof(utf8), NULL, NULL);
        if (bytes > 1) {
            DWORD written = 0;
            WriteFile(hFile, utf8, (DWORD)(bytes - 1), &written, NULL);
        }
        CloseHandle(hFile);
    }
}

static BOOL IsOfficeAlive(void) {
    HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (snap == INVALID_HANDLE_VALUE) return FALSE;

    PROCESSENTRY32W pe;
    pe.dwSize = sizeof(pe);
    BOOL found = FALSE;
    if (Process32FirstW(snap, &pe)) {
        do {
            if (_wcsicmp(pe.szExeFile, L"wpp.exe") == 0 ||
                _wcsicmp(pe.szExeFile, L"POWERPNT.EXE") == 0) {
                found = TRUE;
                break;
            }
        } while (Process32NextW(snap, &pe));
    }
    CloseHandle(snap);
    return found;
}

static BOOL LaunchOverlay(PROCESS_INFORMATION* pi) {
    ZeroMemory(pi, sizeof(*pi));
    wchar_t cmdLine[MAX_PATH + 4];
    swprintf_s(cmdLine, MAX_PATH + 4, L"\"%s\"", g_overlayExe);

    wchar_t workDir[MAX_PATH];
    wcscpy_s(workDir, MAX_PATH, g_overlayExe);
    wchar_t* slash = wcsrchr(workDir, L'\\');
    if (slash) *slash = L'\0';

    STARTUPINFOW si;
    ZeroMemory(&si, sizeof(si));
    si.cb = sizeof(si);
    si.dwFlags = STARTF_USESHOWWINDOW;
    si.wShowWindow = SW_SHOWNOACTIVATE;

    BOOL ok = CreateProcessW(g_overlayExe, cmdLine, NULL, NULL, FALSE,
        CREATE_NO_WINDOW, NULL, slash ? workDir : NULL, &si, pi);
    if (!ok) {
        LogMsg(L"failed to launch overlay '%s' err=%lu", g_overlayExe, GetLastError());
    }
    return ok;
}

static void StopOverlay(PROCESS_INFORMATION* pi) {
    if (!pi->hProcess) return;

    HANDLE ev = OpenEventW(EVENT_MODIFY_STATE, FALSE, OVERLAY_EXIT_EVENT_NAME);
    if (ev) {
        SetEvent(ev);
        CloseHandle(ev);
    }

    if (WaitForSingleObject(pi->hProcess, 2000) == WAIT_TIMEOUT) {
        LogMsg(L"overlay did not exit gracefully, terminating pid=%lu", pi->dwProcessId);
        TerminateProcess(pi->hProcess, 0);
        WaitForSingleObject(pi->hProcess, 1000);
    }

    CloseHandle(pi->hThread);
    CloseHandle(pi->hProcess);
    ZeroMemory(pi, sizeof(*pi));
}

static void PrintLine(HANDLE out, const char* text) {
    DWORD written = 0;
    WriteFile(out, text, (DWORD)strlen(text), &written, NULL);
}

static int RunVerify(void) {
    BOOL attached = AttachConsole(ATTACH_PARENT_PROCESS);
    HANDLE out = GetStdHandle(STD_OUTPUT_HANDLE);
    char buf[512];

    DWORD attr = GetFileAttributesW(g_overlayExe);
    BOOL exeExists = (attr != INVALID_FILE_ATTRIBUTES) && !(attr & FILE_ATTRIBUTE_DIRECTORY);

    HANDLE testMutex = OpenMutexW(SYNCHRONIZE, FALSE, WATCHER_MUTEX_NAME);
    BOOL alreadyRunning = (testMutex != NULL);
    if (testMutex) CloseHandle(testMutex);

    BOOL officeAlive = IsOfficeAlive();

    wchar_t probeFile[MAX_PATH];
    swprintf_s(probeFile, MAX_PATH, L"%s\\.verify_tmp", g_logDir);
    HANDLE hf = CreateFileW(probeFile, GENERIC_WRITE, 0, NULL, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    BOOL logWritable = (hf != INVALID_HANDLE_VALUE);
    if (hf != INVALID_HANDLE_VALUE) {
        CloseHandle(hf);
        DeleteFileW(probeFile);
    }

    if (out && out != INVALID_HANDLE_VALUE) {
        sprintf_s(buf, sizeof(buf),
            "PPTBoardWatcher verify\r\n"
            "  version: 1.0.0\r\n"
            "  overlay_exists: %s\r\n"
            "  log_writable: %s\r\n"
            "  watcher_running: %s\r\n"
            "  office_alive: %s\r\n",
            exeExists ? "PASS" : "FAIL",
            logWritable ? "PASS" : "FAIL",
            alreadyRunning ? "YES" : "NO",
            officeAlive ? "YES" : "NO");
        PrintLine(out, buf);
    }

    LogMsg(L"/verify exe=%d logWritable=%d running=%d office=%d",
        exeExists, logWritable, alreadyRunning, officeAlive);

    if (attached) FreeConsole();
    return (exeExists && logWritable) ? 0 : 1;
}

int WINAPI wWinMain(HINSTANCE hInst, HINSTANCE hPrev, LPWSTR lpCmdLine, int nShow) {
    (void)hInst; (void)hPrev; (void)nShow;
    InitPaths();

    if (lpCmdLine && wcsstr(lpCmdLine, L"/verify") != NULL) {
        return RunVerify();
    }

    HANDLE hMutex = CreateMutexW(NULL, TRUE, WATCHER_MUTEX_NAME);
    if (!hMutex || GetLastError() == ERROR_ALREADY_EXISTS) {
        if (hMutex) CloseHandle(hMutex);
        return 0;
    }

    HANDLE hExitEvent = CreateEventW(NULL, TRUE, FALSE, WATCHER_EXIT_EVENT_NAME);
    LogMsg(L"watcher started v1.0.0 target='%s'", g_overlayExe);

    PROCESS_INFORMATION overlayPi;
    ZeroMemory(&overlayPi, sizeof(overlayPi));
    int restarts = 0;
    BOOL giveUpForSession = FALSE;

    for (;;) {
        if (hExitEvent && WaitForSingleObject(hExitEvent, 0) == WAIT_OBJECT_0) {
            LogMsg(L"watcher exit event signaled");
            break;
        }

        BOOL officeAlive = IsOfficeAlive();

        if (overlayPi.hProcess) {
            DWORD wait = WaitForSingleObject(overlayPi.hProcess, 0);
            if (wait == WAIT_OBJECT_0) {
                DWORD code = 0;
                GetExitCodeProcess(overlayPi.hProcess, &code);
                CloseHandle(overlayPi.hThread);
                CloseHandle(overlayPi.hProcess);
                ZeroMemory(&overlayPi, sizeof(overlayPi));

                if (officeAlive) {
                    if (restarts < MAX_RESTARTS) {
                        restarts++;
                        LogMsg(L"overlay exited (code=%lu) while Office alive, restart %d/%d",
                            code, restarts, MAX_RESTARTS);
                        Sleep(400);
                        if (!LaunchOverlay(&overlayPi)) {
                            giveUpForSession = (restarts >= MAX_RESTARTS);
                        }
                    } else if (!giveUpForSession) {
                        giveUpForSession = TRUE;
                        LogMsg(L"overlay exited (code=%lu) while Office alive, max restarts reached (%d/%d), waiting for Office exit",
                            code, MAX_RESTARTS, MAX_RESTARTS);
                    }
                } else {
                    LogMsg(L"overlay exited cleanly after Office exit (code=%lu)", code);
                }
            } else if (!officeAlive) {
                LogMsg(L"Office exited, stopping overlay pid=%lu", overlayPi.dwProcessId);
                StopOverlay(&overlayPi);
                restarts = 0;
                giveUpForSession = FALSE;
            }
        } else {
            if (officeAlive) {
                if (!giveUpForSession) {
                    if (LaunchOverlay(&overlayPi)) {
                        LogMsg(L"launched overlay pid=%lu (Office detected)", overlayPi.dwProcessId);
                    } else {
                        restarts++;
                        if (restarts >= MAX_RESTARTS) {
                            giveUpForSession = TRUE;
                            LogMsg(L"launch failed %d/%d, waiting for Office exit", restarts, MAX_RESTARTS);
                        }
                    }
                }
            } else {
                if (restarts > 0 || giveUpForSession) {
                    LogMsg(L"Office exited, resetting restart counter (%d -> 0)", restarts);
                    restarts = 0;
                    giveUpForSession = FALSE;
                }
            }
        }

        if (hExitEvent) {
            if (WaitForSingleObject(hExitEvent, POLL_MS) == WAIT_OBJECT_0) {
                LogMsg(L"watcher exit event signaled");
                break;
            }
        } else {
            Sleep(POLL_MS);
        }
    }

    StopOverlay(&overlayPi);
    if (hExitEvent) CloseHandle(hExitEvent);
    ReleaseMutex(hMutex);
    CloseHandle(hMutex);
    LogMsg(L"watcher stopped");
    return 0;
}

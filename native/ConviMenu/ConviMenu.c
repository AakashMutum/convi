// "Convert with convi" in the Windows 11 right-click menu.
//
// Windows 11 only shows entries from packaged apps at the top level of the
// File Explorer context menu. installer/explorer-menu holds a sparse package
// whose manifest points at this DLL in the convi install folder; Explorer
// creates the command object below for every right-click on files.
//
// The code runs inside Explorer's process, so it stays small: only Windows
// system libraries, one registry read while the menu is built, and Invoke
// starts convi.exe and returns at once.
//
// The interfaces are declared here instead of taken from shobjidl.h, so any
// C compiler with windows.h builds it.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <objbase.h>
#include <shlwapi.h>

// {8C3A1E52-5B7D-4E36-9F0A-2D6C4B1E7A93}: must match installer/explorer-menu/AppxManifest.xml.
static const CLSID CLSID_ConviMenu = {0x8c3a1e52, 0x5b7d, 0x4e36, {0x9f, 0x0a, 0x2d, 0x6c, 0x4b, 0x1e, 0x7a, 0x93}};
static const IID IID_IUnknown_ = {0x00000000, 0x0000, 0x0000, {0xc0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46}};
static const IID IID_IClassFactory_ = {0x00000001, 0x0000, 0x0000, {0xc0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46}};
static const IID IID_IExplorerCommand_ = {0xa08ce4d0, 0xfa25, 0x44ab, {0xb5, 0x7c, 0xc7, 0xb1, 0xc3, 0x23, 0xe0, 0xb9}};

#define TITLE L"Convert with convi"
#define APP_EXE L"convi.exe"
// The app writes 1 here while "Right-click menu" is on in Settings, 0 when off.
// The package itself needs administrator rights to add, so switching the entry
// off and on again goes through this value instead.
#define SETTINGS_KEY L"Software\\convi"
#define SETTINGS_VALUE L"ExplorerMenu"
// CreateProcess takes at most 32767 characters; longer selections go through a list file.
#define MAX_COMMAND 32000

// ---- Minimal interface declarations ----------------------------------------------------------

typedef struct IShellItem IShellItem;
typedef struct IShellItemArray IShellItemArray;
typedef struct IBindCtx_ IBindCtx_;
typedef struct IEnumExplorerCommand IEnumExplorerCommand;

typedef enum { SIGDN_FILESYSPATH_ = (int)0x80058000 } SIGDN_;
typedef DWORD SFGAOF_;

typedef struct IShellItemVtbl
{
    HRESULT(STDMETHODCALLTYPE *QueryInterface)(IShellItem *, REFIID, void **);
    ULONG(STDMETHODCALLTYPE *AddRef)(IShellItem *);
    ULONG(STDMETHODCALLTYPE *Release)(IShellItem *);
    HRESULT(STDMETHODCALLTYPE *BindToHandler)(IShellItem *, void *, const GUID *, REFIID, void **);
    HRESULT(STDMETHODCALLTYPE *GetParent)(IShellItem *, IShellItem **);
    HRESULT(STDMETHODCALLTYPE *GetDisplayName)(IShellItem *, SIGDN_, LPWSTR *);
    HRESULT(STDMETHODCALLTYPE *GetAttributes)(IShellItem *, SFGAOF_, SFGAOF_ *);
    HRESULT(STDMETHODCALLTYPE *Compare)(IShellItem *, IShellItem *, DWORD, int *);
} IShellItemVtbl;
struct IShellItem { const IShellItemVtbl *lpVtbl; };

typedef struct IShellItemArrayVtbl
{
    HRESULT(STDMETHODCALLTYPE *QueryInterface)(IShellItemArray *, REFIID, void **);
    ULONG(STDMETHODCALLTYPE *AddRef)(IShellItemArray *);
    ULONG(STDMETHODCALLTYPE *Release)(IShellItemArray *);
    HRESULT(STDMETHODCALLTYPE *BindToHandler)(IShellItemArray *, void *, const GUID *, REFIID, void **);
    HRESULT(STDMETHODCALLTYPE *GetPropertyStore)(IShellItemArray *, int, REFIID, void **);
    HRESULT(STDMETHODCALLTYPE *GetPropertyDescriptionList)(IShellItemArray *, const void *, REFIID, void **);
    HRESULT(STDMETHODCALLTYPE *GetAttributes)(IShellItemArray *, int, SFGAOF_, SFGAOF_ *);
    HRESULT(STDMETHODCALLTYPE *GetCount)(IShellItemArray *, DWORD *);
    HRESULT(STDMETHODCALLTYPE *GetItemAt)(IShellItemArray *, DWORD, IShellItem **);
    HRESULT(STDMETHODCALLTYPE *EnumItems)(IShellItemArray *, void **);
} IShellItemArrayVtbl;
struct IShellItemArray { const IShellItemArrayVtbl *lpVtbl; };

// SFGAO flags used to decide whether the command applies.
#define SFGAO_FILESYSTEM_ 0x40000000UL
#define SFGAO_FOLDER_ 0x20000000UL
#define SFGAO_STREAM_ 0x00400000UL
// EXPCMDSTATE and EXPCMDFLAGS values.
#define ECS_ENABLED_ 0
#define ECS_HIDDEN_ 2
#define ECF_DEFAULT_ 0

typedef struct ExplorerCommand ExplorerCommand;
typedef struct ExplorerCommandVtbl
{
    HRESULT(STDMETHODCALLTYPE *QueryInterface)(ExplorerCommand *, REFIID, void **);
    ULONG(STDMETHODCALLTYPE *AddRef)(ExplorerCommand *);
    ULONG(STDMETHODCALLTYPE *Release)(ExplorerCommand *);
    HRESULT(STDMETHODCALLTYPE *GetTitle)(ExplorerCommand *, IShellItemArray *, LPWSTR *);
    HRESULT(STDMETHODCALLTYPE *GetIcon)(ExplorerCommand *, IShellItemArray *, LPWSTR *);
    HRESULT(STDMETHODCALLTYPE *GetToolTip)(ExplorerCommand *, IShellItemArray *, LPWSTR *);
    HRESULT(STDMETHODCALLTYPE *GetCanonicalName)(ExplorerCommand *, GUID *);
    HRESULT(STDMETHODCALLTYPE *GetState)(ExplorerCommand *, IShellItemArray *, BOOL, DWORD *);
    HRESULT(STDMETHODCALLTYPE *Invoke)(ExplorerCommand *, IShellItemArray *, IBindCtx_ *);
    HRESULT(STDMETHODCALLTYPE *GetFlags)(ExplorerCommand *, DWORD *);
    HRESULT(STDMETHODCALLTYPE *EnumSubCommands)(ExplorerCommand *, IEnumExplorerCommand **);
} ExplorerCommandVtbl;
struct ExplorerCommand
{
    const ExplorerCommandVtbl *lpVtbl;
    volatile LONG refs;
};

typedef struct Factory Factory;
typedef struct FactoryVtbl
{
    HRESULT(STDMETHODCALLTYPE *QueryInterface)(Factory *, REFIID, void **);
    ULONG(STDMETHODCALLTYPE *AddRef)(Factory *);
    ULONG(STDMETHODCALLTYPE *Release)(Factory *);
    HRESULT(STDMETHODCALLTYPE *CreateInstance)(Factory *, IUnknown *, REFIID, void **);
    HRESULT(STDMETHODCALLTYPE *LockServer)(Factory *, BOOL);
} FactoryVtbl;
struct Factory { const FactoryVtbl *lpVtbl; };

static HMODULE g_module;
static volatile LONG g_locks;

// ---- Helpers (no C runtime) ------------------------------------------------------------------

static BOOL SameGuid(const GUID *a, const GUID *b)
{
    const BYTE *x = (const BYTE *)a;
    const BYTE *y = (const BYTE *)b;
    for (int i = 0; i < (int)sizeof(GUID); i++)
        if (x[i] != y[i])
            return FALSE;
    return TRUE;
}

static int Length(const WCHAR *s)
{
    int n = 0;
    while (s[n])
        n++;
    return n;
}

/// Copies a string into memory Explorer frees with CoTaskMemFree.
static HRESULT Duplicate(const WCHAR *text, LPWSTR *result)
{
    int n = Length(text);
    WCHAR *copy = (WCHAR *)CoTaskMemAlloc((SIZE_T)(n + 1) * sizeof(WCHAR));
    if (!copy)
        return E_OUTOFMEMORY;
    for (int i = 0; i <= n; i++)
        copy[i] = text[i];
    *result = copy;
    return S_OK;
}

/// Full path of convi.exe, which sits next to this DLL.
static BOOL AppPath(WCHAR *buffer, DWORD size)
{
    DWORD n = GetModuleFileNameW(g_module, buffer, size);
    if (n == 0 || n >= size)
        return FALSE;
    while (n > 0 && buffer[n - 1] != L'\\')
        n--;
    int name = Length(APP_EXE);
    if (n == 0 || n + (DWORD)name + 1 > size)
        return FALSE;
    for (int i = 0; i <= name; i++)
        buffer[n + i] = APP_EXE[i];
    return TRUE;
}

static BOOL SwitchedOn(void)
{
    HKEY key;
    if (RegOpenKeyExW(HKEY_CURRENT_USER, SETTINGS_KEY, 0, KEY_QUERY_VALUE, &key) != ERROR_SUCCESS)
        return FALSE;
    DWORD value = 0, size = sizeof(value), type = 0;
    LONG rc = RegQueryValueExW(key, SETTINGS_VALUE, NULL, &type, (BYTE *)&value, &size);
    RegCloseKey(key);
    return rc == ERROR_SUCCESS && type == REG_DWORD && value != 0;
}

/// Grows a heap buffer of characters; on failure the buffer is freed and NULL returned.
typedef struct Text
{
    WCHAR *data;
    int length;
    int capacity;
} Text;

static BOOL Append(Text *t, const WCHAR *s, int n)
{
    if (t->length + n + 1 > t->capacity)
    {
        int capacity = t->capacity ? t->capacity : 1024;
        while (t->length + n + 1 > capacity)
            capacity *= 2;
        WCHAR *grown = t->data ? (WCHAR *)HeapReAlloc(GetProcessHeap(), 0, t->data, (SIZE_T)capacity * sizeof(WCHAR))
                               : (WCHAR *)HeapAlloc(GetProcessHeap(), 0, (SIZE_T)capacity * sizeof(WCHAR));
        if (!grown)
            return FALSE;
        t->data = grown;
        t->capacity = capacity;
    }
    for (int i = 0; i < n; i++)
        t->data[t->length + i] = s[i];
    t->length += n;
    t->data[t->length] = 0;
    return TRUE;
}

static void Free(Text *t)
{
    if (t->data)
        HeapFree(GetProcessHeap(), 0, t->data);
    t->data = NULL;
    t->length = t->capacity = 0;
}

/// Appends "path" in quotes. File names cannot contain quotes, so no escaping is needed.
static BOOL AppendQuoted(Text *t, const WCHAR *s)
{
    return Append(t, L" \"", 2) && Append(t, s, Length(s)) && Append(t, L"\"", 1);
}

/// True when every selected item is a file on disk (not a folder, not inside a ZIP).
static BOOL AllFiles(IShellItemArray *items)
{
    if (!items)
        return FALSE;
    SFGAOF_ attributes = 0;
    SFGAOF_ mask = SFGAO_FILESYSTEM_ | SFGAO_FOLDER_ | SFGAO_STREAM_;
    // SIATTRIBFLAGS_AND = 1: the flags all items share.
    if (FAILED(items->lpVtbl->GetAttributes(items, 1, mask, &attributes)))
        return FALSE;
    if (!(attributes & SFGAO_FILESYSTEM_))
        return FALSE;
    // A ZIP file is both a folder and a stream; treat it as a file.
    if ((attributes & SFGAO_FOLDER_) && !(attributes & SFGAO_STREAM_))
        return FALSE;
    return TRUE;
}

// ---- IExplorerCommand --------------------------------------------------------------------------

static HRESULT STDMETHODCALLTYPE Cmd_QueryInterface(ExplorerCommand *self, REFIID riid, void **out)
{
    if (!out)
        return E_POINTER;
    if (SameGuid(riid, &IID_IUnknown_) || SameGuid(riid, &IID_IExplorerCommand_))
    {
        *out = self;
        self->lpVtbl->AddRef(self);
        return S_OK;
    }
    *out = NULL;
    return E_NOINTERFACE;
}

static ULONG STDMETHODCALLTYPE Cmd_AddRef(ExplorerCommand *self)
{
    return (ULONG)InterlockedIncrement(&self->refs);
}

static ULONG STDMETHODCALLTYPE Cmd_Release(ExplorerCommand *self)
{
    LONG n = InterlockedDecrement(&self->refs);
    if (n == 0)
    {
        HeapFree(GetProcessHeap(), 0, self);
        InterlockedDecrement(&g_locks);
    }
    return (ULONG)n;
}

static HRESULT STDMETHODCALLTYPE Cmd_GetTitle(ExplorerCommand *self, IShellItemArray *items, LPWSTR *name)
{
    (void)self;
    (void)items;
    return Duplicate(TITLE, name);
}

static HRESULT STDMETHODCALLTYPE Cmd_GetIcon(ExplorerCommand *self, IShellItemArray *items, LPWSTR *icon)
{
    (void)self;
    (void)items;
    WCHAR path[MAX_PATH + 4];
    if (!AppPath(path, MAX_PATH))
        return E_FAIL;
    int n = Length(path);
    path[n] = L',';
    path[n + 1] = L'0';
    path[n + 2] = 0;
    return Duplicate(path, icon);
}

static HRESULT STDMETHODCALLTYPE Cmd_GetToolTip(ExplorerCommand *self, IShellItemArray *items, LPWSTR *tip)
{
    (void)self;
    (void)items;
    *tip = NULL;
    return E_NOTIMPL;
}

static HRESULT STDMETHODCALLTYPE Cmd_GetCanonicalName(ExplorerCommand *self, GUID *guid)
{
    (void)self;
    *guid = CLSID_ConviMenu;
    return S_OK;
}

static HRESULT STDMETHODCALLTYPE Cmd_GetState(ExplorerCommand *self, IShellItemArray *items, BOOL slowOk, DWORD *state)
{
    (void)self;
    (void)slowOk;
    *state = SwitchedOn() && AllFiles(items) ? ECS_ENABLED_ : ECS_HIDDEN_;
    return S_OK;
}

/// Starts: convi.exe --wheel "a" "b" ... (or --wheel-list file for very long selections).
static HRESULT STDMETHODCALLTYPE Cmd_Invoke(ExplorerCommand *self, IShellItemArray *items, IBindCtx_ *context)
{
    (void)self;
    (void)context;
    if (!items)
        return E_INVALIDARG;
    WCHAR exe[MAX_PATH];
    if (!AppPath(exe, MAX_PATH))
        return E_FAIL;

    DWORD count = 0;
    if (FAILED(items->lpVtbl->GetCount(items, &count)) || count == 0)
        return S_OK;

    Text paths = {0};
    BOOL ok = TRUE;
    for (DWORD i = 0; i < count && ok; i++)
    {
        IShellItem *item = NULL;
        if (FAILED(items->lpVtbl->GetItemAt(items, i, &item)) || !item)
            continue;
        LPWSTR path = NULL;
        if (SUCCEEDED(item->lpVtbl->GetDisplayName(item, SIGDN_FILESYSPATH_, &path)) && path)
        {
            ok = AppendQuoted(&paths, path);
            CoTaskMemFree(path);
        }
        item->lpVtbl->Release(item);
    }
    if (!ok || paths.length == 0)
    {
        Free(&paths);
        return ok ? S_OK : E_OUTOFMEMORY;
    }

    Text command = {0};
    ok = Append(&command, L"\"", 1) && Append(&command, exe, Length(exe)) && Append(&command, L"\" --wheel", 9);
    if (ok && command.length + paths.length < MAX_COMMAND)
    {
        ok = Append(&command, paths.data, paths.length);
    }
    else if (ok)
    {
        // Too long for one command line: hand the list over in a temporary file, one path per line.
        WCHAR folder[MAX_PATH], file[MAX_PATH];
        ok = GetTempPathW(MAX_PATH, folder) && GetTempFileNameW(folder, L"cvi", 0, file);
        if (ok)
        {
            HANDLE h = CreateFileW(file, GENERIC_WRITE, 0, NULL, CREATE_ALWAYS, FILE_ATTRIBUTE_TEMPORARY, NULL);
            ok = h != INVALID_HANDLE_VALUE;
            if (ok)
            {
                // The quoted list becomes one path per line: replace '" "' joins with line breaks.
                for (int i = 0; i < paths.length; i++)
                    if (paths.data[i] == L'"')
                        paths.data[i] = L'\n';
                DWORD written = 0;
                ok = WriteFile(h, paths.data, (DWORD)paths.length * sizeof(WCHAR), &written, NULL);
                CloseHandle(h);
            }
            ok = ok && Append(&command, L"-list \"", 7) && Append(&command, file, Length(file)) && Append(&command, L"\"", 1);
        }
    }

    HRESULT hr = E_FAIL;
    if (ok)
    {
        STARTUPINFOW si;
        PROCESS_INFORMATION pi;
        ZeroMemory(&si, sizeof(si));
        ZeroMemory(&pi, sizeof(pi));
        si.cb = sizeof(si);
        if (CreateProcessW(exe, command.data, NULL, NULL, FALSE, 0, NULL, NULL, &si, &pi))
        {
            // Let convi bring its wheel to the front.
            AllowSetForegroundWindow(pi.dwProcessId);
            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
            hr = S_OK;
        }
        else
        {
            hr = HRESULT_FROM_WIN32(GetLastError());
        }
    }
    Free(&command);
    Free(&paths);
    return hr;
}

static HRESULT STDMETHODCALLTYPE Cmd_GetFlags(ExplorerCommand *self, DWORD *flags)
{
    (void)self;
    *flags = ECF_DEFAULT_;
    return S_OK;
}

static HRESULT STDMETHODCALLTYPE Cmd_EnumSubCommands(ExplorerCommand *self, IEnumExplorerCommand **list)
{
    (void)self;
    *list = NULL;
    return E_NOTIMPL;
}

static const ExplorerCommandVtbl CommandVtbl = {
    Cmd_QueryInterface, Cmd_AddRef, Cmd_Release, Cmd_GetTitle, Cmd_GetIcon, Cmd_GetToolTip,
    Cmd_GetCanonicalName, Cmd_GetState, Cmd_Invoke, Cmd_GetFlags, Cmd_EnumSubCommands,
};

// ---- Class factory -----------------------------------------------------------------------------

static HRESULT STDMETHODCALLTYPE Fac_QueryInterface(Factory *self, REFIID riid, void **out)
{
    if (!out)
        return E_POINTER;
    if (SameGuid(riid, &IID_IUnknown_) || SameGuid(riid, &IID_IClassFactory_))
    {
        *out = self;
        InterlockedIncrement(&g_locks);
        return S_OK;
    }
    *out = NULL;
    return E_NOINTERFACE;
}

static ULONG STDMETHODCALLTYPE Fac_AddRef(Factory *self)
{
    (void)self;
    InterlockedIncrement(&g_locks);
    return 2;
}

static ULONG STDMETHODCALLTYPE Fac_Release(Factory *self)
{
    (void)self;
    InterlockedDecrement(&g_locks);
    return 1;
}

static HRESULT STDMETHODCALLTYPE Fac_CreateInstance(Factory *self, IUnknown *outer, REFIID riid, void **out)
{
    (void)self;
    if (!out)
        return E_POINTER;
    *out = NULL;
    if (outer)
        return CLASS_E_NOAGGREGATION;
    ExplorerCommand *cmd = (ExplorerCommand *)HeapAlloc(GetProcessHeap(), 0, sizeof(ExplorerCommand));
    if (!cmd)
        return E_OUTOFMEMORY;
    cmd->lpVtbl = &CommandVtbl;
    cmd->refs = 1;
    InterlockedIncrement(&g_locks);
    HRESULT hr = cmd->lpVtbl->QueryInterface(cmd, riid, out);
    cmd->lpVtbl->Release(cmd);
    return hr;
}

static HRESULT STDMETHODCALLTYPE Fac_LockServer(Factory *self, BOOL lock)
{
    (void)self;
    if (lock)
        InterlockedIncrement(&g_locks);
    else
        InterlockedDecrement(&g_locks);
    return S_OK;
}

static const FactoryVtbl FactoryVtable = {Fac_QueryInterface, Fac_AddRef, Fac_Release, Fac_CreateInstance, Fac_LockServer};
static Factory g_factory = {&FactoryVtable};

// ---- Exports -----------------------------------------------------------------------------------

BOOL WINAPI DllMain(HINSTANCE instance, DWORD reason, LPVOID reserved)
{
    (void)reserved;
    if (reason == DLL_PROCESS_ATTACH)
    {
        g_module = instance;
        DisableThreadLibraryCalls(instance);
    }
    return TRUE;
}

STDAPI DllGetClassObject(REFCLSID clsid, REFIID riid, void **out)
{
    if (!out)
        return E_POINTER;
    *out = NULL;
    if (!SameGuid(clsid, &CLSID_ConviMenu))
        return CLASS_E_CLASSNOTAVAILABLE;
    return g_factory.lpVtbl->QueryInterface(&g_factory, riid, out);
}

STDAPI DllCanUnloadNow(void)
{
    return g_locks == 0 ? S_OK : S_FALSE;
}

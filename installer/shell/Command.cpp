#include <windows.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <wrl.h>
#include <wrl/module.h>
#include <string>
#include <memory>

using namespace Microsoft::WRL;
extern "C" IMAGE_DOS_HEADER __ImageBase;

static HRESULT GetAppPath(std::wstring& path) {
    path.resize(32768);
    DWORD n = GetModuleFileNameW(reinterpret_cast<HMODULE>(&__ImageBase), path.data(), DWORD(path.size()));
    if (!n || n >= path.size()) return HRESULT_FROM_WIN32(GetLastError());
    path.resize(n);
    path.resize(path.find_last_of(L'\\') + 1);
    path += L"DCopy.exe";
    return S_OK;
}

enum class Mode { Root, All, Git };

class __declspec(uuid("324F3339-532F-4A39-A652-488F604CA5B9")) Command final
    : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IExplorerCommand> {
    Mode mode;
public:
    explicit Command(Mode m = Mode::Root) : mode(m) {}
    IFACEMETHODIMP GetTitle(IShellItemArray*, LPWSTR* value) override {
        return SHStrDupW(mode == Mode::Root ? L"DCopy" :
            mode == Mode::Git ? L"仅复制 Git 修改" : L"复制全部内容", value);
    }
    IFACEMETHODIMP GetIcon(IShellItemArray*, LPWSTR* value) override try {
        *value = nullptr;
        if (mode != Mode::Root) return E_NOTIMPL;
        std::wstring path;
        HRESULT hr = GetAppPath(path);
        return FAILED(hr) ? hr : SHStrDupW((path + L",0").c_str(), value);
    } catch (...) { return E_OUTOFMEMORY; }
    IFACEMETHODIMP GetToolTip(IShellItemArray*, LPWSTR* value) override {
        *value = nullptr; return E_NOTIMPL;
    }
    IFACEMETHODIMP GetCanonicalName(GUID* id) override {
        *id = __uuidof(Command);
        id->Data1 += static_cast<unsigned>(mode);
        return S_OK;
    }
    IFACEMETHODIMP GetState(IShellItemArray* items, BOOL, EXPCMDSTATE* state) override {
        DWORD count = 0;
        *state = items && SUCCEEDED(items->GetCount(&count)) && count ? ECS_ENABLED : ECS_HIDDEN;
        return S_OK;
    }
    IFACEMETHODIMP Invoke(IShellItemArray* items, IBindCtx*) override try {
        if (!items || mode == Mode::Root) return E_INVALIDARG;
        DWORD count = 0;
        HRESULT hr = items->GetCount(&count);
        if (FAILED(hr) || !count) return E_INVALIDARG;
        std::wstring exe;
        if (FAILED(hr = GetAppPath(exe))) return hr;
        std::wstring cmd = L"\"" + exe + (mode == Mode::Git ? L"\" --git" : L"\" --all");
        for (DWORD i = 0; i < count; ++i) {
            ComPtr<IShellItem> item;
            if (FAILED(hr = items->GetItemAt(i, &item))) return hr;
            PWSTR raw = nullptr;
            if (FAILED(hr = item->GetDisplayName(SIGDN_FILESYSPATH, &raw))) return hr;
            std::unique_ptr<wchar_t, decltype(&CoTaskMemFree)> path(raw, CoTaskMemFree);
            cmd += L" \"";
            cmd += raw;
            if (cmd.back() == L'\\') cmd += L'\\';
            cmd += L'"';
            if (cmd.size() >= 32767) return HRESULT_FROM_WIN32(ERROR_FILENAME_EXCED_RANGE);
        }
        STARTUPINFOW startup{sizeof(startup)};
        PROCESS_INFORMATION pi{};
        if (!CreateProcessW(exe.c_str(), cmd.data(), nullptr, nullptr, FALSE, 0, nullptr,
                nullptr, &startup, &pi)) return HRESULT_FROM_WIN32(GetLastError());
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
        return S_OK;
    } catch (...) { return E_OUTOFMEMORY; }
    IFACEMETHODIMP GetFlags(EXPCMDFLAGS* flags) override {
        *flags = mode == Mode::Root ? ECF_HASSUBCOMMANDS : ECF_DEFAULT;
        return S_OK;
    }
    IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** result) override;
};

class Commands final : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IEnumExplorerCommand> {
    ULONG index = 0;
public:
    IFACEMETHODIMP Next(ULONG count, IExplorerCommand** result, ULONG* fetched) override {
        if (!result || (!fetched && count != 1)) return E_POINTER;
        ULONG n = 0;
        while (n < count && index < 2) {
            auto item = Make<Command>(index == 0 ? Mode::All : Mode::Git);
            if (!item) {
                while (n) result[--n]->Release();
                return E_OUTOFMEMORY;
            }
            result[n++] = item.Detach();
            ++index;
        }
        if (fetched) *fetched = n;
        return n == count ? S_OK : S_FALSE;
    }
    IFACEMETHODIMP Skip(ULONG count) override {
        if (count > 2 - index) { index = 2; return S_FALSE; }
        index += count;
        return S_OK;
    }
    IFACEMETHODIMP Reset() override { index = 0; return S_OK; }
    IFACEMETHODIMP Clone(IEnumExplorerCommand** result) override {
        auto copy = Make<Commands>();
        if (!copy) return E_OUTOFMEMORY;
        copy->index = index;
        return copy.CopyTo(result);
    }
};

HRESULT Command::EnumSubCommands(IEnumExplorerCommand** result) {
    *result = nullptr;
    if (mode != Mode::Root) return E_NOTIMPL;
    auto list = Make<Commands>();
    return list ? list.CopyTo(result) : E_OUTOFMEMORY;
}

CoCreatableClass(Command);
#pragma comment(linker, "/export:DllGetClassObject")
#pragma comment(linker, "/export:DllCanUnloadNow")
STDAPI DllGetClassObject(REFCLSID id, REFIID iid, void** out) {
    return Module<InProc>::GetModule().GetClassObject(id, iid, out);
}
STDAPI DllCanUnloadNow() {
    return Module<InProc>::GetModule().GetObjectCount() ? S_FALSE : S_OK;
}

#include <windows.h>
#include <shlobj.h>
#include <wrl.h>
#include <cstdio>
#include <initializer_list>
using Microsoft::WRL::ComPtr;
#define CHECK(x) if (!(x)) return __LINE__
int wmain(int argc, wchar_t** argv) {
    CHECK(argc == 2);
    auto dll = LoadLibraryW(argv[1]);
    CHECK(dll);
    auto factory = reinterpret_cast<decltype(&DllGetClassObject)>(GetProcAddress(dll,"DllGetClassObject"));
    CHECK(factory);
    CLSID id;
    CHECK(SUCCEEDED(CLSIDFromString(L"{324F3339-532F-4A39-A652-488F604CA5B9}", &id)));
    ComPtr<IClassFactory> f;
    CHECK(SUCCEEDED(factory(id, IID_PPV_ARGS(&f))));
    ComPtr<IExplorerCommand> root;
    CHECK(SUCCEEDED(f->CreateInstance(nullptr, IID_PPV_ARGS(&root))));
    ComPtr<IEnumExplorerCommand> list;
    CHECK(SUCCEEDED(root->EnumSubCommands(&list)));
    for (auto name : {L"复制全部内容", L"仅复制 Git 修改"}) {
        ComPtr<IExplorerCommand> child;
        CHECK(list->Next(1, &child, nullptr) == S_OK);
        PWSTR title = nullptr;
        CHECK(SUCCEEDED(child->GetTitle(nullptr, &title)));
        CHECK(wcscmp(title, name) == 0);
        CoTaskMemFree(title);
    }
    ComPtr<IExplorerCommand> extra;
    CHECK(list->Next(1, &extra, nullptr) == S_FALSE);
    puts("Both DCopy subcommands verified");
}

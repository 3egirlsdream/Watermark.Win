// Both .NET runtimes are self-contained. Keep the universal entry point in
// Contents/MacOS so AppKit and Launch Services see the installed Litograph.app.
#import <Foundation/Foundation.h>
#include <dlfcn.h>
#include <stdio.h>

int main(int argc, char **argv) {
    @autoreleasepool {
#if defined(__arm64__)
        NSString *rid = @"osx-arm64";
#else
        NSString *rid = @"osx-x64";
#endif
        NSBundle *bundle = NSBundle.mainBundle;
        NSString *runtime = [bundle.resourcePath stringByAppendingPathComponent:rid];
        NSString *fxr = [runtime stringByAppendingPathComponent:@"libhostfxr.dylib"];
        NSString *assembly = [runtime stringByAppendingPathComponent:@"Watermark.Avalonia.dll"];
        void *library = dlopen(fxr.fileSystemRepresentation, RTLD_NOW | RTLD_LOCAL);
        if (!library) { fprintf(stderr, "%s\n", dlerror()); return 1; }
        typedef int (*host_main)(int, const char **, const char *, const char *, const char *);
        host_main run = (host_main)dlsym(library, "hostfxr_main_startupinfo");
        if (!run) { fprintf(stderr, "%s\n", dlerror()); return 1; }
        return run(argc, (const char **)argv, bundle.executablePath.fileSystemRepresentation,
                   runtime.fileSystemRepresentation, assembly.fileSystemRepresentation);
    }
}

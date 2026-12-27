// The few Windows calls Browser.cs and Pictures.cs make under Wine, for TvBrowserRecoveryTest on Linux: every "Windows" path
// is the Linux path itself. Built by the test (gcc -shared -fPIC).
#include <fcntl.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include <sys/mman.h>
#include <sys/stat.h>
#include <unistd.h>
void* GetModuleHandle(const char* n) { return (void*)1; }
void* GetProcAddress(void* m, const char* n) { return (void*)1; }
void* GetProcessHeap(void) { return (void*)1; }
int HeapFree(void* h, uint32_t f, void* p) { free(p); return 1; }
char* wine_get_unix_file_name(const uint16_t* dos) {
  size_t n = 0;
  while (dos[n]) n++;
  char* s = malloc(n + 1);
  for (size_t i = 0; i <= n; i++) s[i] = (char)dos[i];   // ASCII paths only
  return s;
}
uint16_t* wine_get_dos_file_name(const char* unix_name) {
  size_t n = strlen(unix_name);
  uint16_t* s = malloc((n + 1) * 2);
  for (size_t i = 0; i <= n; i++) s[i] = (unsigned char)unix_name[i];
  return s;
}
// a mapped file: its handles are file descriptors + 16, its views keep their size in front of them in a table
static struct { void* at; size_t size; } views[64];
void* CreateFileW(const uint16_t* path, uint32_t a, uint32_t s, void* sec, uint32_t c, uint32_t f, void* t) {
  char* p = wine_get_unix_file_name(path);
  int fd = open(p, O_RDWR);
  free(p);
  return fd < 0 ? (void*)-1 : (void*)(intptr_t)(fd + 16);
}
void* CreateFileMappingW(void* file, void* sec, uint32_t prot, uint32_t hi, uint32_t lo, const uint16_t* name) {
  return (void*)(intptr_t)(dup((int)(intptr_t)file - 16) + 16);
}
void* OpenFileMappingW(uint32_t access, int inherit, const uint16_t* name) { return 0; }
void* MapViewOfFile(void* mapping, uint32_t access, uint32_t hi, uint32_t lo, size_t bytes) {
  struct stat st;
  int fd = (int)(intptr_t)mapping - 16;
  if (fstat(fd, &st)) return 0;
  void* at = mmap(0, st.st_size, PROT_READ | PROT_WRITE, MAP_SHARED, fd, 0);
  if (at == MAP_FAILED) return 0;
  for (int i = 0; i < 64; i++) if (!views[i].at) { views[i].at = at; views[i].size = st.st_size; break; }
  return at;
}
int UnmapViewOfFile(void* at) {
  for (int i = 0; i < 64; i++) if (views[i].at == at) { munmap(at, views[i].size); views[i].at = 0; return 1; }
  return 0;
}
int CloseHandle(void* h) { return close((int)(intptr_t)h - 16) == 0; }

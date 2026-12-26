/* macOS: clang -O2 -Wall -Wextra tests/Fm27Editor.Helper.Tests/plugin_heap_test.c -o /tmp/plugin-heap-test && /tmp/plugin-heap-test */
#include <assert.h>
#define FM27_PLUGIN
#include "../../src/Fm27Editor.Helper/fm27_helper.c"

int main(void)
{
    g_tasks[0].used = 1;
    g_tasks[0].task = mach_task_self();
    int sockets[2];
    assert(socketpair(AF_UNIX, SOCK_STREAM, 0, sockets) == 0);
    void *block = calloc(1, 73);
    assert(block != NULL);
    buffer request = {0};
    assert(buf_u32(&request, 1) == 0);
    assert(buf_u64(&request, (uintptr_t)block) == 0);
    reader r = {request.data, request.data + request.len};
    op_heap_check(sockets[0], &r);

    uint32_t length, status, tag;
    uint64_t size, start, bytes;
    assert(read_exact(sockets[1], &length, sizeof length) == 0 && length == 32);
    assert(read_exact(sockets[1], &status, sizeof status) == 0 && status == 0);
    assert(read_exact(sockets[1], &tag, sizeof tag) == 0);
    assert(read_exact(sockets[1], &size, sizeof size) == 0);
    assert(read_exact(sockets[1], &start, sizeof start) == 0);
    assert(read_exact(sockets[1], &bytes, sizeof bytes) == 0);
    assert(start <= (uintptr_t)block && (uintptr_t)block + 73 <= start + bytes);
    assert(size >= 73 && size == malloc_size(block));
    assert(g_tasks[0].calloc_code == 0 && g_tasks[0].calloc_data == 0);

    free(request.data);
    free(block);
    close(sockets[0]);
    close(sockets[1]);
    puts("Plugin heap check passed");
    return 0;
}

/* 复现修复后安装器的读取链路（与 installer.c 逻辑一致，用同一份 miniz） */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "miniz.h"
#include "miniz_zip.h"

#define TRAILER_SIZE 13
#define TRAILER_MAGIC "TLPK1"

static int Wanted(const char *name, size_t glen, const char *group)
{
    if (strncmp(name, group, glen) == 0) return 1;
    if (strncmp(name, "payload/", 8) == 0 && strchr(name + 8, '/') == NULL) return 1;
    return 0;
}

int main(int argc, char **argv)
{
    if (argc < 3) { printf("usage: %s <exe> <group>\n", argv[0]); return 1; }
    FILE *f = fopen(argv[1], "rb");
    if (!f) { printf("FAIL: open\n"); return 1; }
    fseek(f, 0, SEEK_END);
    long long sz = ftell(f);
    fseek(f, sz - TRAILER_SIZE, SEEK_SET);
    unsigned char trailer[TRAILER_SIZE];
    if (fread(trailer, 1, TRAILER_SIZE, f) != TRAILER_SIZE || memcmp(trailer + 8, TRAILER_MAGIC, 5) != 0)
    { printf("FAIL: trailer/magic\n"); return 1; }

    /* 与 C 端一字不差的循环：i 从 7 递减到 0（=小端读取，与 struct.pack("<Q") 匹配） */
    unsigned long long ziplen = 0;
    for (int i = 7; i >= 0; i--) ziplen = (ziplen << 8) | trailer[i];
    printf("trailer ok, ziplen = %llu (%.1f MB)\n", ziplen, ziplen / 1048576.0);
    if (ziplen <= 0 || ziplen > (unsigned long long)(sz - 32)) { printf("FAIL: ziplen bounds\n"); return 1; }

    unsigned char *buf = malloc(ziplen);
    fseek(f, sz - (long long)ziplen - TRAILER_SIZE, SEEK_SET);
    if (fread(buf, 1, ziplen, f) != ziplen) { printf("FAIL: zip read\n"); return 1; }
    fclose(f);

    /* 修复后的调用：传入真实长度 */
    mz_zip_archive z; memset(&z, 0, sizeof(z));
    if (!mz_zip_reader_init_mem(&z, buf, (size_t)ziplen, 0))
    { printf("FAIL: init_mem (ZIP 无效)\n"); return 1; }
    printf("init_mem OK（修复生效）\n");

    const char *group = argv[2];
    int n = (int)mz_zip_reader_get_num_files(&z);
    printf("total entries: %d\n", n);

    int wanted = 0;
    unsigned long long tot = 0;
    for (int i = 0; i < n; i++)
    {
        mz_zip_archive_file_stat st;
        if (!mz_zip_reader_file_stat(&z, i, &st)) { printf("FAIL: stat %d\n", i); return 1; }
        if (Wanted(st.m_filename, strlen(group), group))
        { wanted++; tot += st.m_uncomp_size; }
    }
    printf("wanted(%s): %d 个文件, 共 %.1f MB 未压缩\n", group, wanted, tot / 1048576.0);

    /* 全量解压校验（CRC）：与安装器同一解压路径 */
    int bad = 0;
    for (int i = 0; i < n; i++)
    {
        mz_zip_archive_file_stat st;
        if (!mz_zip_reader_file_stat(&z, i, &st)) { bad++; continue; }
        size_t out_sz = 0;
        void *p = mz_zip_reader_extract_to_heap(&z, i, &out_sz, 0);
        if (!p) { printf("CRC/extract FAIL: %s\n", st.m_filename); bad++; }
        else free(p);
    }
    printf("%s: %d/%d 全部解压+CRC 通过\n", bad ? "FAIL" : "PASS", n - bad, n);
    mz_zip_reader_end(&z);
    return bad ? 1 : 0;
}

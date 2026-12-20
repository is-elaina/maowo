#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
music_unlock_gui.py —— 主流音乐平台加密文件解密工具（图形界面版）

单文件、零第三方依赖（仅用 Python 自带的 tkinter）。支持解密：
  网易云音乐 .ncm/.uc · QQ 音乐 QMCv1/QMCv2/.tm*/.cache · 酷狗 .kgm/.kgma/.vpr
  酷我 .kwm · 虾米 .xm · 咪咕 .mg3d · 汽水音乐 CENC 加密 MP4/M4A（需 PlayAuth 或密钥）
  另带汽水音乐「在线取歌 / 电脑版缓存一键解密」对话框（免登录搜索、解析分享链接、下载；
  自动读取电脑版 LunaCacheV2\\entries.db 里的 PlayAuth 并解密缓存音频）

输出格式与品质：
  · 输出格式：原格式（不转换）/ MP3 / WAV / FLAC / M4A(AAC) / AAC / OGG / OPUS
  · 输出品质：自动（保持源品质）/ 普通（≈128kbps）/ 高品（≈192kbps）/ 优品（≈320kbps）/ 无损（FLAC/WAV）
  · 添加文件后自动识别源品质并显示在“品质”列；普通音频（mp3/flac/wav 等）也可批量加入转码。
  · 低音质选成高音质时会弹窗：“低音质转成高品音质格式，音质不会提升，且文件占用会加大”，并列出相关音乐文件。
  · 转码/转换格式需要 ffmpeg（放同目录、加入 PATH，或设置环境变量 FFMPEG_BINARY；也可 pip install imageio-ffmpeg）。

使用方法：
    1) 直接双击运行（Windows 下可双击同目录的“启动音乐解密工具.bat”）；
       或命令行：python3 music_unlock_gui.py
    2) 点“添加文件 / 添加文件夹”，选输出目录与选项，点“开始解密”。

命令行版：同目录的 music_unlock.py（用法见 README.md）。
仅用于解密你本人合法获取的音乐文件，请勿用于传播侵权内容。
"""

import argparse
import base64
import json
import math
import os
import re
import shutil
import struct
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid

VERSION = "1.2.0"
_CHUNK = 1 << 22  # 分块处理大小（4MB）


class DecryptError(Exception):
    """解密失败（文件损坏、格式不支持或缺少密钥）。"""


class NotEncrypted(Exception):
    """文件本身已是标准音频，无需解密；异常参数为识别出的音频格式。"""


# ============================================================================
# 通用工具
# ============================================================================

def _u32le(buf, off):
    return int.from_bytes(buf[off:off + 4], "little")


def _u32be(buf, off):
    return int.from_bytes(buf[off:off + 4], "big")


def _periodic_slice(pattern, start, length):
    """取周期字节串 pattern 从 start 开始、长度 length 的片段。"""
    n = len(pattern)
    off = start % n
    need = off + length
    if need <= n:
        return pattern[off:need]
    reps = need // n + 1
    return (pattern * reps)[off:need]


def _xor_chunks(a, b):
    """等长字节串按大整数异或（C 级速度）。"""
    n = len(a)
    out = bytearray(n)
    for i in range(0, n, _CHUNK):
        j = min(n, i + _CHUNK)
        x = int.from_bytes(a[i:j], "big") ^ int.from_bytes(b[i:j], "big")
        out[i:j] = x.to_bytes(j - i, "big")
    return bytes(out)


def _xor_with_periodic(data, pattern, start=0):
    """把 data 与周期密钥流（pattern 循环）异或。"""
    n = len(data)
    out = bytearray(n)
    for i in range(0, n, _CHUNK):
        j = min(n, i + _CHUNK)
        ks = _periodic_slice(pattern, start + i, j - i)
        out[i:j] = _xor_chunks(data[i:j], ks)
    return bytes(out)


def _b64_decode_lenient(data):
    """宽松的 Base64 解码（忽略非法字符、自动补全 '='）。"""
    tbl = bytearray(c for c in data
                    if c in b"ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/=")
    pad = (-len(tbl)) % 4
    if pad:
        tbl += b"=" * pad
    try:
        return base64.b64decode(bytes(tbl))
    except Exception:
        return b""


def sniff_audio_ext(data, fallback=""):
    """根据文件头魔数识别音频真实格式。"""
    if data.startswith(b"fLaC"):
        return "flac"
    if data.startswith(b"OggS"):
        return "ogg"
    if data.startswith(b"ID3"):
        return "mp3"
    if len(data) >= 2 and data[0] == 0xFF and data[1] in (0xF1, 0xF9):
        return "aac"
    if len(data) >= 2 and data[0] == 0xFF and (data[1] & 0xE0) == 0xE0:
        return "mp3"
    if data.startswith(b"RIFF"):
        return "wav"
    if len(data) >= 8 and data[4:8] == b"ftyp":
        return "m4a"
    if data.startswith(b"\x30\x26\xB2\x75\x8E\x66\xCF\x11"):
        return "wma"
    if data.startswith(b"MAC "):
        return "ape"
    if data.startswith(b"FRM8"):
        return "dff"
    if data[:4] == b"FORM" and data[8:12] in (b"AIFF", b"AIFC"):
        return "aiff"
    if data.startswith(b"wvpk"):
        return "wv"
    if data.startswith(b"TTA1"):
        return "tta"
    return fallback


def _fmt_size(n):
    if n < 1024:
        return "%d B" % n
    if n < 1024 * 1024:
        return "%.1f KB" % (n / 1024.0)
    return "%.2f MB" % (n / 1024.0 / 1024.0)


# ============================================================================
# AES-128（ECB）—— 仅用于网易云 NCM 内嵌密钥与元数据的解密
# ============================================================================

_AES_SBOX = bytes([
    0x63, 0x7C, 0x77, 0x7B, 0xF2, 0x6B, 0x6F, 0xC5, 0x30, 0x01, 0x67, 0x2B, 0xFE, 0xD7, 0xAB, 0x76,
    0xCA, 0x82, 0xC9, 0x7D, 0xFA, 0x59, 0x47, 0xF0, 0xAD, 0xD4, 0xA2, 0xAF, 0x9C, 0xA4, 0x72, 0xC0,
    0xB7, 0xFD, 0x93, 0x26, 0x36, 0x3F, 0xF7, 0xCC, 0x34, 0xA5, 0xE5, 0xF1, 0x71, 0xD8, 0x31, 0x15,
    0x04, 0xC7, 0x23, 0xC3, 0x18, 0x96, 0x05, 0x9A, 0x07, 0x12, 0x80, 0xE2, 0xEB, 0x27, 0xB2, 0x75,
    0x09, 0x83, 0x2C, 0x1A, 0x1B, 0x6E, 0x5A, 0xA0, 0x52, 0x3B, 0xD6, 0xB3, 0x29, 0xE3, 0x2F, 0x84,
    0x53, 0xD1, 0x00, 0xED, 0x20, 0xFC, 0xB1, 0x5B, 0x6A, 0xCB, 0xBE, 0x39, 0x4A, 0x4C, 0x58, 0xCF,
    0xD0, 0xEF, 0xAA, 0xFB, 0x43, 0x4D, 0x33, 0x85, 0x45, 0xF9, 0x02, 0x7F, 0x50, 0x3C, 0x9F, 0xA8,
    0x51, 0xA3, 0x40, 0x8F, 0x92, 0x9D, 0x38, 0xF5, 0xBC, 0xB6, 0xDA, 0x21, 0x10, 0xFF, 0xF3, 0xD2,
    0xCD, 0x0C, 0x13, 0xEC, 0x5F, 0x97, 0x44, 0x17, 0xC4, 0xA7, 0x7E, 0x3D, 0x64, 0x5D, 0x19, 0x73,
    0x60, 0x81, 0x4F, 0xDC, 0x22, 0x2A, 0x90, 0x88, 0x46, 0xEE, 0xB8, 0x14, 0xDE, 0x5E, 0x0B, 0xDB,
    0xE0, 0x32, 0x3A, 0x0A, 0x49, 0x06, 0x24, 0x5C, 0xC2, 0xD3, 0xAC, 0x62, 0x91, 0x95, 0xE4, 0x79,
    0xE7, 0xC8, 0x37, 0x6D, 0x8D, 0xD5, 0x4E, 0xA9, 0x6C, 0x56, 0xF4, 0xEA, 0x65, 0x7A, 0xAE, 0x08,
    0xBA, 0x78, 0x25, 0x2E, 0x1C, 0xA6, 0xB4, 0xC6, 0xE8, 0xDD, 0x74, 0x1F, 0x4B, 0xBD, 0x8B, 0x8A,
    0x70, 0x3E, 0xB5, 0x66, 0x48, 0x03, 0xF6, 0x0E, 0x61, 0x35, 0x57, 0xB9, 0x86, 0xC1, 0x1D, 0x9E,
    0xE1, 0xF8, 0x98, 0x11, 0x69, 0xD9, 0x8E, 0x94, 0x9B, 0x1E, 0x87, 0xE9, 0xCE, 0x55, 0x28, 0xDF,
    0x8C, 0xA1, 0x89, 0x0D, 0xBF, 0xE6, 0x42, 0x68, 0x41, 0x99, 0x2D, 0x0F, 0xB0, 0x54, 0xBB, 0x16,
])

_AES_INV_SBOX = bytes([
    0x52, 0x09, 0x6A, 0xD5, 0x30, 0x36, 0xA5, 0x38, 0xBF, 0x40, 0xA3, 0x9E, 0x81, 0xF3, 0xD7, 0xFB,
    0x7C, 0xE3, 0x39, 0x82, 0x9B, 0x2F, 0xFF, 0x87, 0x34, 0x8E, 0x43, 0x44, 0xC4, 0xDE, 0xE9, 0xCB,
    0x54, 0x7B, 0x94, 0x32, 0xA6, 0xC2, 0x23, 0x3D, 0xEE, 0x4C, 0x95, 0x0B, 0x42, 0xFA, 0xC3, 0x4E,
    0x08, 0x2E, 0xA1, 0x66, 0x28, 0xD9, 0x24, 0xB2, 0x76, 0x5B, 0xA2, 0x49, 0x6D, 0x8B, 0xD1, 0x25,
    0x72, 0xF8, 0xF6, 0x64, 0x86, 0x68, 0x98, 0x16, 0xD4, 0xA4, 0x5C, 0xCC, 0x5D, 0x65, 0xB6, 0x92,
    0x6C, 0x70, 0x48, 0x50, 0xFD, 0xED, 0xB9, 0xDA, 0x5E, 0x15, 0x46, 0x57, 0xA7, 0x8D, 0x9D, 0x84,
    0x90, 0xD8, 0xAB, 0x00, 0x8C, 0xBC, 0xD3, 0x0A, 0xF7, 0xE4, 0x58, 0x05, 0xB8, 0xB3, 0x45, 0x06,
    0xD0, 0x2C, 0x1E, 0x8F, 0xCA, 0x3F, 0x0F, 0x02, 0xC1, 0xAF, 0xBD, 0x03, 0x01, 0x13, 0x8A, 0x6B,
    0x3A, 0x91, 0x11, 0x41, 0x4F, 0x67, 0xDC, 0xEA, 0x97, 0xF2, 0xCF, 0xCE, 0xF0, 0xB4, 0xE6, 0x73,
    0x96, 0xAC, 0x74, 0x22, 0xE7, 0xAD, 0x35, 0x85, 0xE2, 0xF9, 0x37, 0xE8, 0x1C, 0x75, 0xDF, 0x6E,
    0x47, 0xF1, 0x1A, 0x71, 0x1D, 0x29, 0xC5, 0x89, 0x6F, 0xB7, 0x62, 0x0E, 0xAA, 0x18, 0xBE, 0x1B,
    0xFC, 0x56, 0x3E, 0x4B, 0xC6, 0xD2, 0x79, 0x20, 0x9A, 0xDB, 0xC0, 0xFE, 0x78, 0xCD, 0x5A, 0xF4,
    0x1F, 0xDD, 0xA8, 0x33, 0x88, 0x07, 0xC7, 0x31, 0xB1, 0x12, 0x10, 0x59, 0x27, 0x80, 0xEC, 0x5F,
    0x60, 0x51, 0x7F, 0xA9, 0x19, 0xB5, 0x4A, 0x0D, 0x2D, 0xE5, 0x7A, 0x9F, 0x93, 0xC9, 0x9C, 0xEF,
    0xA0, 0xE0, 0x3B, 0x4D, 0xAE, 0x2A, 0xF5, 0xB0, 0xC8, 0xEB, 0xBB, 0x3C, 0x83, 0x53, 0x99, 0x61,
    0x17, 0x2B, 0x04, 0x7E, 0xBA, 0x77, 0xD6, 0x26, 0xE1, 0x69, 0x14, 0x63, 0x55, 0x21, 0x0C, 0x7D,
])

_AES_RCON = (0x01, 0x02, 0x04, 0x08, 0x10, 0x20, 0x40, 0x80, 0x1B, 0x36)


def _gmul(a, b):
    p = 0
    for _ in range(8):
        if b & 1:
            p ^= a
        hi = a & 0x80
        a = (a << 1) & 0xFF
        if hi:
            a ^= 0x1B
        b >>= 1
    return p


_AES_MUL2 = bytes(_gmul(x, 2) for x in range(256))
_AES_MUL3 = bytes(_gmul(x, 3) for x in range(256))
_AES_MUL9 = bytes(_gmul(x, 9) for x in range(256))
_AES_MUL11 = bytes(_gmul(x, 11) for x in range(256))
_AES_MUL13 = bytes(_gmul(x, 13) for x in range(256))
_AES_MUL14 = bytes(_gmul(x, 14) for x in range(256))


def _aes_expand_key(key):
    if len(key) != 16:
        raise DecryptError("AES 密钥长度必须为 16 字节")
    words = [list(key[i * 4:i * 4 + 4]) for i in range(4)]
    for i in range(4, 44):
        temp = words[i - 1][:]
        if i % 4 == 0:
            temp = temp[1:] + temp[:1]
            temp = [_AES_SBOX[b] for b in temp]
            temp[0] ^= _AES_RCON[i // 4 - 1]
        words.append([words[i - 4][j] ^ temp[j] for j in range(4)])
    return [bytes(b for w in words[r * 4:r * 4 + 4] for b in w) for r in range(11)]


def _aes_decrypt_block(block, rks):
    s = [block[i] ^ rks[10][i] for i in range(16)]
    inv_sbox = _AES_INV_SBOX
    m9, m11, m13, m14 = _AES_MUL9, _AES_MUL11, _AES_MUL13, _AES_MUL14
    for rnd in range(9, -1, -1):
        # InvShiftRows
        s = [s[0], s[13], s[10], s[7], s[4], s[1], s[14], s[11],
             s[8], s[5], s[2], s[15], s[12], s[9], s[6], s[3]]
        # InvSubBytes + AddRoundKey
        rk = rks[rnd]
        s = [inv_sbox[s[i]] ^ rk[i] for i in range(16)]
        if rnd == 0:
            break
        # InvMixColumns
        for c in range(0, 16, 4):
            a0, a1, a2, a3 = s[c], s[c + 1], s[c + 2], s[c + 3]
            s[c] = m14[a0] ^ m11[a1] ^ m13[a2] ^ m9[a3]
            s[c + 1] = m9[a0] ^ m14[a1] ^ m11[a2] ^ m13[a3]
            s[c + 2] = m13[a0] ^ m9[a1] ^ m14[a2] ^ m11[a3]
            s[c + 3] = m11[a0] ^ m13[a1] ^ m9[a2] ^ m14[a3]
    return bytes(s)


def _aes_encrypt_block(block, rks):
    sbox = _AES_SBOX
    m2, m3 = _AES_MUL2, _AES_MUL3
    s = [block[i] ^ rks[0][i] for i in range(16)]
    for rnd in range(1, 11):
        # SubBytes
        s = [sbox[b] for b in s]
        # ShiftRows
        s = [s[0], s[5], s[10], s[15], s[4], s[9], s[14], s[3],
             s[8], s[13], s[2], s[7], s[12], s[1], s[6], s[11]]
        # MixColumns
        if rnd != 10:
            for c in range(0, 16, 4):
                a0, a1, a2, a3 = s[c], s[c + 1], s[c + 2], s[c + 3]
                s[c] = m2[a0] ^ m3[a1] ^ a2 ^ a3
                s[c + 1] = a0 ^ m2[a1] ^ m3[a2] ^ a3
                s[c + 2] = a0 ^ a1 ^ m2[a2] ^ m3[a3]
                s[c + 3] = m3[a0] ^ a1 ^ a2 ^ m2[a3]
        rk = rks[rnd]
        s = [s[i] ^ rk[i] for i in range(16)]
    return bytes(s)


def _aes_ecb_decrypt(data, key, unpad=True):
    if not data or len(data) % 16:
        raise DecryptError("AES 密文长度无效")
    rks = _aes_expand_key(key)
    out = bytearray(len(data))
    for i in range(0, len(data), 16):
        out[i:i + 16] = _aes_decrypt_block(data[i:i + 16], rks)
    if unpad:
        pad = out[-1]
        if pad < 1 or pad > 16 or bytes(out[-pad:]) != bytes([pad]) * pad:
            raise DecryptError("AES 解密失败（填充校验不通过）")
        del out[-pad:]
    return bytes(out)


def _aes_ctr_xor_pure(key, counter16, data):
    """纯 Python 的 AES-128-CTR：对 data 与计数器从 counter16 开始（128 位大端递增）的密钥流异或。"""
    rks = _aes_expand_key(key)
    n = len(data)
    out = bytearray(n)
    ctr = int.from_bytes(counter16, "big")
    pos = 0
    while pos < n:
        ks = _aes_encrypt_block(ctr.to_bytes(16, "big"), rks)
        end = min(n, pos + 16)
        ln = end - pos
        x = int.from_bytes(data[pos:end], "big") ^ int.from_bytes(ks[:ln], "big")
        out[pos:end] = x.to_bytes(ln, "big")
        ctr = (ctr + 1) & 0xFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF
        pos = end
    return bytes(out)


def _aes_ctr_xor(key, counter16, data):
    """AES-128-CTR。若环境里有 cryptography 或 pycryptodome 则自动加速，否则用纯 Python 实现。"""
    try:
        from cryptography.hazmat.primitives.ciphers import Cipher, algorithms, modes
        enc = Cipher(algorithms.AES(key), modes.CTR(counter16)).encryptor()
        return enc.update(data) + enc.finalize()
    except Exception:
        pass
    try:
        from Crypto.Cipher import AES as _CryptoAES
        return _CryptoAES.new(key, _CryptoAES.MODE_CTR, nonce=b"", initial_value=counter16).decrypt(data)
    except Exception:
        pass
    return _aes_ctr_xor_pure(key, counter16, data)


# ============================================================================
# 网易云音乐 NCM / 缓存 UC
# ============================================================================

_NCM_MAGIC = b"CTENFDAM"
_NCM_CORE_KEY = bytes.fromhex("687A4852416D736F356B496E62617857")
_NCM_META_KEY = bytes.fromhex("2331346C6A6B5F215C5D2630553C2728")


def _ncm_keybox(stream_key):
    box = list(range(256))
    j = 0
    klen = len(stream_key)
    for i in range(256):
        j = (box[i] + j + stream_key[i % klen]) & 0xFF
        box[i], box[j] = box[j], box[i]
    out = bytearray(256)
    for i in range(256):
        k = (i + 1) & 0xFF
        a = box[k]
        b = box[(a + k) & 0xFF]
        out[i] = box[(a + b) & 0xFF]
    return bytes(out)


def _decrypt_ncm(data):
    if not data.startswith(_NCM_MAGIC):
        raise DecryptError("不是有效的 NCM 文件（文件头应为 CTENFDAM）")
    if len(data) < 16:
        raise DecryptError("NCM 文件过短")

    pos = 10
    key_len = _u32le(data, pos)
    pos += 4
    if pos + key_len > len(data):
        raise DecryptError("NCM 文件损坏：密钥区长度异常")
    key_enc = bytes(b ^ 0x64 for b in data[pos:pos + key_len])
    pos += key_len
    stream_key = _aes_ecb_decrypt(key_enc, _NCM_CORE_KEY)
    if len(stream_key) <= 17:
        raise DecryptError("NCM 密钥解析失败")
    # 正常为 "neteasecloudmusic"（17 字节）前缀
    stream_key = stream_key[17:]
    keybox = _ncm_keybox(stream_key)

    meta = {}
    if pos + 4 > len(data):
        raise DecryptError("NCM 文件损坏：缺少元数据长度")
    meta_len = _u32le(data, pos)
    pos += 4
    if meta_len:
        if pos + meta_len > len(data):
            raise DecryptError("NCM 文件损坏：元数据区长度异常")
        meta_enc = bytes(b ^ 0x63 for b in data[pos:pos + meta_len])
        pos += meta_len
        try:
            raw = _b64_decode_lenient(meta_enc[22:])
            plain = _aes_ecb_decrypt(raw, _NCM_META_KEY)
            text = plain.decode("utf-8", "replace")
            colon = text.find(":")
            if colon >= 0:
                obj = json.loads(text[colon + 1:])
                if text[:colon] == "dj" and isinstance(obj, dict):
                    obj = obj.get("mainMusic") or {}
                if isinstance(obj, dict):
                    meta = obj
        except Exception:
            meta = {}

    # 元数据之后：4 字节 CRC + 1 字节间隔 + 4 字节封面区长度 + 4 字节封面数据长度 + 封面数据
    if pos + 13 > len(data):
        raise DecryptError("NCM 文件损坏：缺少封面区字段")
    frame_len = _u32le(data, pos + 5)
    cover_len = _u32le(data, pos + 9)
    cover = b""
    if cover_len and frame_len:
        cover = data[pos + 13:pos + 13 + min(cover_len, frame_len)]
    pos += 13 + frame_len
    if pos > len(data):
        raise DecryptError("NCM 文件损坏：封面区长度异常")

    audio = _xor_with_periodic(data[pos:], keybox, 0)

    artists = []
    for item in meta.get("artist") or []:
        if isinstance(item, str):
            artists.append(item)
        elif isinstance(item, (list, tuple)) and item:
            artists.append(str(item[0]))
    info = {
        "title": meta.get("musicName") or "",
        "album": meta.get("album") or "",
        "artists": artists,
        "cover": cover,
    }
    fmt = str(meta.get("format") or "").lower()
    ext = sniff_audio_ext(audio, fmt if fmt in ("mp3", "flac", "ogg", "m4a", "wav") else "mp3")
    return audio, ext, info, "网易云 NCM"


def _decrypt_uc(data):
    out = _xor_with_periodic(data, b"\xA3", 0)
    ext = sniff_audio_ext(out, "")
    if not ext:
        raise DecryptError("按网易云缓存（.uc）解密后不是可识别的音频格式")
    return out, ext, {}, "网易云缓存 UC"


# ============================================================================
# QQ 音乐 QMC（v1 静态 / v2 Map / v2 RC4 / QTag / EncV2）
# ============================================================================

_QMC_STATIC_BOX = bytes([
    0x77, 0x48, 0x32, 0x73, 0xDE, 0xF2, 0xC0, 0xC8, 0x95, 0xEC, 0x30, 0xB2, 0x51, 0xC3, 0xE1, 0xA0,
    0x9E, 0xE6, 0x9D, 0xCF, 0xFA, 0x7F, 0x14, 0xD1, 0xCE, 0xB8, 0xDC, 0xC3, 0x4A, 0x67, 0x93, 0xD6,
    0x28, 0xC2, 0x91, 0x70, 0xCA, 0x8D, 0xA2, 0xA4, 0xF0, 0x08, 0x61, 0x90, 0x7E, 0x6F, 0xA2, 0xE0,
    0xEB, 0xAE, 0x3E, 0xB6, 0x67, 0xC7, 0x92, 0xF4, 0x91, 0xB5, 0xF6, 0x6C, 0x5E, 0x84, 0x40, 0xF7,
    0xF3, 0x1B, 0x02, 0x7F, 0xD5, 0xAB, 0x41, 0x89, 0x28, 0xF4, 0x25, 0xCC, 0x52, 0x11, 0xAD, 0x43,
    0x68, 0xA6, 0x41, 0x8B, 0x84, 0xB5, 0xFF, 0x2C, 0x92, 0x4A, 0x26, 0xD8, 0x47, 0x6A, 0x7C, 0x95,
    0x61, 0xCC, 0xE6, 0xCB, 0xBB, 0x3F, 0x47, 0x58, 0x89, 0x75, 0xC3, 0x75, 0xA1, 0xD9, 0xAF, 0xCC,
    0x08, 0x73, 0x17, 0xDC, 0xAA, 0x9A, 0xA2, 0x16, 0x41, 0xD8, 0xA2, 0x06, 0xC6, 0x8B, 0xFC, 0x66,
    0x34, 0x9F, 0xCF, 0x18, 0x23, 0xA0, 0x0A, 0x74, 0xE7, 0x2B, 0x27, 0x70, 0x92, 0xE9, 0xAF, 0x37,
    0xE6, 0x8C, 0xA7, 0xBC, 0x62, 0x65, 0x9C, 0xC2, 0x08, 0xC9, 0x88, 0xB3, 0xF3, 0x43, 0xAC, 0x74,
    0x2C, 0x0F, 0xD4, 0xAF, 0xA1, 0xC3, 0x01, 0x64, 0x95, 0x4E, 0x48, 0x9F, 0xF4, 0x35, 0x78, 0x95,
    0x7A, 0x39, 0xD6, 0x6A, 0xA0, 0x6D, 0x40, 0xE8, 0x4F, 0xA8, 0xEF, 0x11, 0x1D, 0xF3, 0x1B, 0x3F,
    0x3F, 0x07, 0xDD, 0x6F, 0x5B, 0x19, 0x30, 0x19, 0xFB, 0xEF, 0x0E, 0x37, 0xF0, 0x0E, 0xCD, 0x16,
    0x49, 0xFE, 0x53, 0x47, 0x13, 0x1A, 0xBD, 0xA4, 0xF1, 0x40, 0x19, 0x60, 0x0E, 0xED, 0x68, 0x09,
    0x06, 0x5F, 0x4D, 0xCF, 0x3D, 0x1A, 0xFE, 0x20, 0x77, 0xE4, 0xD9, 0xDA, 0xF9, 0xA4, 0x2B, 0x76,
    0x1C, 0x71, 0xDB, 0x00, 0xBC, 0xFD, 0x0C, 0x6C, 0xA5, 0x47, 0xF7, 0xF6, 0x00, 0x79, 0x4A, 0x11,
])

_TEA_DELTA = 0x9E3779B9
_QMC_MIX_KEY1 = bytes([0x33, 0x38, 0x36, 0x5A, 0x4A, 0x59, 0x21, 0x40,
                       0x23, 0x2A, 0x24, 0x25, 0x5E, 0x26, 0x29, 0x28])
_QMC_MIX_KEY2 = bytes([0x2A, 0x2A, 0x23, 0x21, 0x28, 0x23, 0x24, 0x25,
                       0x26, 0x5E, 0x61, 0x31, 0x63, 0x5A, 0x2C, 0x54])


def _tea_decrypt_block(block, k):
    v0, v1 = struct.unpack(">II", block)
    k0, k1, k2, k3 = k
    rounds = 32
    s = (_TEA_DELTA * (rounds // 2)) & 0xFFFFFFFF
    for _ in range(rounds // 2):
        v1 = (v1 - ((((v0 << 4) & 0xFFFFFFFF) + k2) ^ (v0 + s) ^ ((v0 >> 5) + k3))) & 0xFFFFFFFF
        v0 = (v0 - ((((v1 << 4) & 0xFFFFFFFF) + k0) ^ (v1 + s) ^ ((v1 >> 5) + k1))) & 0xFFFFFFFF
        s = (s - _TEA_DELTA) & 0xFFFFFFFF
    return struct.pack(">II", v0, v1)


def _decrypt_tencent_tea(inbuf, key):
    """QQ 音乐魔改 TEA（CBC 式链接 + Salt + 7 字节零校验）。"""
    if len(inbuf) % 8 != 0 or len(inbuf) < 16:
        raise DecryptError("QMC 密钥密文长度无效")
    k = struct.unpack(">4I", key)
    SALT_LEN, ZERO_LEN = 2, 7
    tmp = bytearray(_tea_decrypt_block(inbuf[:8], k))
    n_pad = tmp[0] & 0x7
    out_len = len(inbuf) - 1 - n_pad - SALT_LEN - ZERO_LEN
    if out_len < 0:
        raise DecryptError("QMC 密钥填充长度无效")
    out = bytearray(out_len)
    iv_prev = bytes(8)
    iv_cur = inbuf[:8]
    pos = 8
    tmp_idx = 1 + n_pad

    def crypt_block():
        nonlocal iv_prev, iv_cur, pos, tmp_idx, tmp
        iv_prev = iv_cur
        iv_cur = inbuf[pos:pos + 8]
        t = bytearray(tmp)
        for j in range(8):
            t[j] ^= iv_cur[j]
        tmp = bytearray(_tea_decrypt_block(bytes(t), k))
        pos += 8
        tmp_idx = 0

    i = 1
    while i <= SALT_LEN:
        if tmp_idx < 8:
            tmp_idx += 1
            i += 1
        else:
            crypt_block()

    out_pos = 0
    while out_pos < out_len:
        if tmp_idx < 8:
            out[out_pos] = tmp[tmp_idx] ^ iv_prev[tmp_idx]
            out_pos += 1
            tmp_idx += 1
        else:
            crypt_block()

    # 末尾 7 字节应为零（与 iv_prev 相同）
    for _ in range(ZERO_LEN):
        if tmp_idx >= 8:
            crypt_block()
        if tmp[tmp_idx] != iv_prev[tmp_idx]:
            raise DecryptError("QMC 密钥校验失败（zero check failed）")
        tmp_idx += 1
    return bytes(out)


def _simple_make_key(salt=106, length=8):
    out = bytearray()
    for i in range(length):
        out.append(int(abs(math.tan(salt + i * 0.1)) * 100.0) & 0xFF)
    return bytes(out)


def _decrypt_v2_key(key):
    prefix = b"QQMusic EncV2,Key:"
    if len(key) < 18 or key[:18] != prefix:
        return key
    out = _decrypt_tencent_tea(key[18:], _QMC_MIX_KEY1)
    out = _decrypt_tencent_tea(out, _QMC_MIX_KEY2)
    out = _b64_decode_lenient(out)
    if len(out) < 16:
        raise DecryptError("QMC EncV2 密钥解密失败")
    return out


def _qmc_derive_key(raw):
    raw_dec = _b64_decode_lenient(raw)
    if len(raw_dec) < 16:
        raise DecryptError("QMC 密钥解析失败（Base64 解码后过短）")
    raw_dec = _decrypt_v2_key(raw_dec)
    sk = _simple_make_key(106, 8)
    tea_key = bytearray(16)
    for i in range(8):
        tea_key[i << 1] = sk[i]
        tea_key[(i << 1) + 1] = raw_dec[i]
    sub = _decrypt_tencent_tea(raw_dec[8:], bytes(tea_key))
    return raw_dec[:8] + sub


def _qmc_static_mask(offset):
    if offset > 0x7FFF:
        offset %= 0x7FFF
    return _QMC_STATIC_BOX[(offset * offset + 27) & 0xFF]


class _QmcStaticCipher(object):
    kind = "Static"

    def decrypt(self, buf):
        ks = _qmc_keystream_from_mask(_qmc_static_mask, len(buf))
        buf[:] = _xor_chunks(bytes(buf), ks)


class _QmcMapCipher(object):
    kind = "Map"

    def __init__(self, key):
        self.key = key

    def _mask(self, offset):
        if offset > 0x7FFF:
            offset %= 0x7FFF
        idx = (offset * offset + 71214) % len(self.key)
        v = self.key[idx]
        r = ((idx & 7) + 4) % 8
        return ((v << r) | (v >> r)) & 0xFF

    def decrypt(self, buf):
        ks = _qmc_keystream_from_mask(self._mask, len(buf))
        buf[:] = _xor_chunks(bytes(buf), ks)


def _qmc_keystream_from_mask(mask_fn, n):
    cycle = bytes(mask_fn(o) for o in range(0x7FFF))
    if n <= 0x7FFF:
        return cycle[:n]
    head = cycle + bytes([mask_fn(0x7FFF)])
    if n <= 0x8000:
        return head[:n]
    tail = cycle[1:] + cycle[:1]
    rest = n - 0x8000
    return head + (tail * (rest // 0x7FFF + 2))[:rest]


class _QmcRC4Cipher(object):
    kind = "RC4"
    SEGMENT = 5120
    FIRST_SEGMENT = 0x80

    def __init__(self, key):
        self.key = key
        self.N = N = len(key)
        # 注意：JS 里 S 是 Uint8Array，初值为 i & 0xff
        S = [i & 0xFF for i in range(N)]
        j = 0
        for i in range(N):
            j = (S[i] + j + key[i % N]) % N
            S[i], S[j] = S[j], S[i]
        self.S0 = S
        h = 1
        for i in range(N):
            v = key[i]
            if not v:
                continue
            nh = (h * v) & 0xFFFFFFFF
            if nh == 0 or nh <= h:
                break
            h = nh
        self.hash = h

    def _seg_key(self, sid):
        seed = self.key[sid % self.N]
        if seed == 0:  # 真机密钥为可见字符不会出现；防御性处理，避免除零
            return None
        return int((self.hash / ((sid + 1) * seed)) * 100.0) % self.N

    def decrypt(self, buf):
        key = self.key
        N = self.N
        S0 = self.S0
        size = len(buf)
        pos = 0
        # 首段 128 字节：直接取 key[seg_key(i)]
        if pos < size:
            end = min(size, self.FIRST_SEGMENT)
            for i in range(pos, end):
                sk = self._seg_key(i)
                if sk is not None:
                    buf[i] ^= key[sk]
            pos = end
        SEG = self.SEGMENT
        while pos < size:
            seg_start = (pos // SEG) * SEG
            seg_id = pos // SEG
            seg_key = self._seg_key(seg_id)
            skip_len = 0 if seg_key is None else (pos - seg_start) + seg_key
            S = S0.copy()
            j = 0
            k = 0
            end = min(size, seg_start + SEG)
            for _ in range(skip_len):
                j += 1
                if j >= N:
                    j = 0
                k += S[j]
                if k >= N:
                    k -= N
                sj = S[j]
                S[j] = S[k]
                S[k] = sj
            for idx in range(pos, end):
                j += 1
                if j >= N:
                    j = 0
                k += S[j]
                if k >= N:
                    k -= N
                sj = S[j]
                sk = S[k]
                S[j] = sk
                S[k] = sj
                buf[idx] ^= S[(sj + sk) % N]
            pos = end


_QMC_FALLBACK_EXT = {
    "mflac": "flac", "mflac0": "flac", "mflac1": "flac", "mflach": "flac",
    "mgg": "ogg", "mgg0": "ogg", "mgg1": "ogg", "mggl": "ogg", "mmp4": "m4a",
    "qmc2": "ogg", "qmc4": "ogg", "qmc6": "ogg", "qmc8": "ogg", "qmcogg": "ogg",
    "qmcflac": "flac", "qmcra": "ogg", "tkm": "m4a",
    "bkcflac": "flac", "bkcogg": "ogg", "bkcm4a": "m4a", "bkcwav": "wav",
    "bkcape": "ape", "bkcwma": "wma",
    "666c6163": "flac", "6d7033": "mp3", "6f6767": "ogg", "6d3461": "m4a", "776176": "wav",
}

_QMC_EXTS = set(_QMC_FALLBACK_EXT) | {
    "bkcmp3", "qmc0", "qmc3",
}


def _decrypt_qmc(data, ext_hint):
    size = len(data)
    if size < 16:
        raise DecryptError("QMC 文件过短")
    last4 = data[-4:]
    audio_size = 0
    cipher = None

    if last4 == b"QTag":
        key_size = int.from_bytes(data[-8:-4], "big")
        if key_size <= 0 or key_size + 8 >= size:
            raise DecryptError("QMC QTag 密钥长度无效")
        audio_size = size - key_size - 8
        raw_key = data[audio_size:size - 8]
        key_end = raw_key.find(b",")
        if key_end < 0:
            raise DecryptError("QMC QTag 密钥格式无效")
        key = _qmc_derive_key(raw_key[:key_end])
        cipher = _QmcRC4Cipher(key) if len(key) > 300 else _QmcMapCipher(key)
        desc = "QQ音乐 QMCv2/%s(QTag)" % cipher.kind
    elif last4 == b"STag":
        raise DecryptError("该文件为 STag 格式（未内嵌密钥的新版 QQ 音乐加密），无法离线解密")
    else:
        key_size = int.from_bytes(last4, "little")
        if 4 <= key_size < 0x400:
            audio_size = size - key_size - 4
            if audio_size <= 0:
                raise DecryptError("QMC 密钥区长度异常")
            raw_key = data[audio_size:size - 4]
            key = _qmc_derive_key(raw_key)
            cipher = _QmcRC4Cipher(key) if len(key) > 300 else _QmcMapCipher(key)
            desc = "QQ音乐 QMCv2/%s" % cipher.kind
        else:
            audio_size = size
            cipher = _QmcStaticCipher()
            desc = "QQ音乐 QMCv1/Static"

    buf = bytearray(data[:audio_size])
    cipher.decrypt(buf)
    fallback = _QMC_FALLBACK_EXT.get(ext_hint, "mp3")
    ext = sniff_audio_ext(buf, fallback)
    return bytes(buf), ext, {}, desc


def _decrypt_qmc_cache(data):
    """QQ 音乐 .cache：先 XOR 0xF4，再循环左移 2 位。"""
    t1 = bytes(i ^ 0xF4 for i in range(256))
    t2 = bytes(((i & 0x3F) << 2) | (i >> 6) for i in range(256))
    out = data.translate(t1).translate(t2)
    ext = sniff_audio_ext(out, "")
    if not ext:
        raise DecryptError("QQ 音乐缓存解密后不是可识别的音频格式（可能是不支持的缓存类型）")
    return out, ext, {}, "QQ音乐缓存"


# ============================================================================
# 酷狗音乐 KGM / KGMA / VPR
# ============================================================================

_KGM_HEADER = bytes([0x7C, 0xD5, 0x32, 0xEB, 0x86, 0x02, 0x7F, 0x4B,
                     0xA8, 0xAF, 0xA6, 0x8E, 0x0F, 0xFF, 0x99, 0x14])
_VPR_HEADER = bytes([0x05, 0x28, 0xBC, 0x96, 0xE9, 0xE4, 0x5A, 0x43,
                     0x91, 0xAA, 0xBD, 0xD0, 0x7A, 0xF5, 0x36, 0x31])
_VPR_MASK_DIFF = bytes([0x25, 0xDF, 0xE8, 0xA6, 0x75, 0x1E, 0x75, 0x0E,
                        0x2F, 0x80, 0xF3, 0x2D, 0xB8, 0xB6, 0xE3, 0x11, 0x00])
_NIBBLE_SWAP = bytes(b ^ ((b & 0x0F) << 4) for b in range(256))

_KGM_TABLE1 = bytes([
    0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
    0x00, 0x01, 0x21, 0x01, 0x61, 0x01, 0x21, 0x01, 0xE1, 0x01, 0x21, 0x01, 0x61, 0x01, 0x21, 0x01,
    0xD2, 0x23, 0x02, 0x02, 0x42, 0x42, 0x02, 0x02, 0xC2, 0xC2, 0x02, 0x02, 0x42, 0x42, 0x02, 0x02,
    0xD3, 0xD3, 0x02, 0x03, 0x63, 0x43, 0x63, 0x03, 0xE3, 0xC3, 0xE3, 0x03, 0x63, 0x43, 0x63, 0x03,
    0x94, 0xB4, 0x94, 0x65, 0x04, 0x04, 0x04, 0x04, 0x84, 0x84, 0x84, 0x84, 0x04, 0x04, 0x04, 0x04,
    0x95, 0x95, 0x95, 0x95, 0x04, 0x05, 0x25, 0x05, 0xE5, 0x85, 0xA5, 0x85, 0xE5, 0x05, 0x25, 0x05,
    0xD6, 0xB6, 0x96, 0xB6, 0xD6, 0x27, 0x06, 0x06, 0xC6, 0xC6, 0x86, 0x86, 0xC6, 0xC6, 0x06, 0x06,
    0xD7, 0xD7, 0x97, 0x97, 0xD7, 0xD7, 0x06, 0x07, 0xE7, 0xC7, 0xE7, 0x87, 0xE7, 0xC7, 0xE7, 0x07,
    0x18, 0x38, 0x18, 0x78, 0x18, 0x38, 0x18, 0xE9, 0x08, 0x08, 0x08, 0x08, 0x08, 0x08, 0x08, 0x08,
    0x19, 0x19, 0x19, 0x19, 0x19, 0x19, 0x19, 0x19, 0x08, 0x09, 0x29, 0x09, 0x69, 0x09, 0x29, 0x09,
    0xDA, 0x3A, 0x1A, 0x3A, 0x5A, 0x3A, 0x1A, 0x3A, 0xDA, 0x2B, 0x0A, 0x0A, 0x4A, 0x4A, 0x0A, 0x0A,
    0xDB, 0xDB, 0x1B, 0x1B, 0x5B, 0x5B, 0x1B, 0x1B, 0xDB, 0xDB, 0x0A, 0x0B, 0x6B, 0x4B, 0x6B, 0x0B,
    0x9C, 0xBC, 0x9C, 0x7C, 0x1C, 0x3C, 0x1C, 0x7C, 0x9C, 0xBC, 0x9C, 0x6D, 0x0C, 0x0C, 0x0C, 0x0C,
    0x9D, 0x9D, 0x9D, 0x9D, 0x1D, 0x1D, 0x1D, 0x1D, 0x9D, 0x9D, 0x9D, 0x9D, 0x0C, 0x0D, 0x2D, 0x0D,
    0xDE, 0xBE, 0x9E, 0xBE, 0xDE, 0x3E, 0x1E, 0x3E, 0xDE, 0xBE, 0x9E, 0xBE, 0xDE, 0x2F, 0x0E, 0x0E,
    0xDF, 0xDF, 0x9F, 0x9F, 0xDF, 0xDF, 0x1F, 0x1F, 0xDF, 0xDF, 0x9F, 0x9F, 0xDF, 0xDF, 0x0E, 0x0F,
    0x00, 0x20, 0x00, 0x60, 0x00, 0x20, 0x00, 0xE0, 0x00, 0x20, 0x00, 0x60, 0x00, 0x20, 0x00, 0xF1,
])

_KGM_TABLE2 = bytes([
    0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
    0x00, 0x01, 0x23, 0x01, 0x67, 0x01, 0x23, 0x01, 0xEF, 0x01, 0x23, 0x01, 0x67, 0x01, 0x23, 0x01,
    0xDF, 0x21, 0x02, 0x02, 0x46, 0x46, 0x02, 0x02, 0xCE, 0xCE, 0x02, 0x02, 0x46, 0x46, 0x02, 0x02,
    0xDE, 0xDE, 0x02, 0x03, 0x65, 0x47, 0x65, 0x03, 0xED, 0xCF, 0xED, 0x03, 0x65, 0x47, 0x65, 0x03,
    0x9D, 0xBF, 0x9D, 0x63, 0x04, 0x04, 0x04, 0x04, 0x8C, 0x8C, 0x8C, 0x8C, 0x04, 0x04, 0x04, 0x04,
    0x9C, 0x9C, 0x9C, 0x9C, 0x04, 0x05, 0x27, 0x05, 0xEB, 0x8D, 0xAF, 0x8D, 0xEB, 0x05, 0x27, 0x05,
    0xDB, 0xBD, 0x9F, 0xBD, 0xDB, 0x25, 0x06, 0x06, 0xCA, 0xCA, 0x8E, 0x8E, 0xCA, 0xCA, 0x06, 0x06,
    0xDA, 0xDA, 0x9E, 0x9E, 0xDA, 0xDA, 0x06, 0x07, 0xE9, 0xCB, 0xE9, 0x8F, 0xE9, 0xCB, 0xE9, 0x07,
    0x19, 0x3B, 0x19, 0x7F, 0x19, 0x3B, 0x19, 0xE7, 0x08, 0x08, 0x08, 0x08, 0x08, 0x08, 0x08, 0x08,
    0x18, 0x18, 0x18, 0x18, 0x18, 0x18, 0x18, 0x18, 0x08, 0x09, 0x2B, 0x09, 0x6F, 0x09, 0x2B, 0x09,
    0xD7, 0x39, 0x1B, 0x39, 0x5F, 0x39, 0x1B, 0x39, 0xD7, 0x29, 0x0A, 0x0A, 0x4E, 0x4E, 0x0A, 0x0A,
    0xD6, 0xD6, 0x1A, 0x1A, 0x5E, 0x5E, 0x1A, 0x1A, 0xD6, 0xD6, 0x0A, 0x0B, 0x6D, 0x4F, 0x6D, 0x0B,
    0x95, 0xB7, 0x95, 0x7B, 0x1D, 0x3F, 0x1D, 0x7B, 0x95, 0xB7, 0x95, 0x6B, 0x0C, 0x0C, 0x0C, 0x0C,
    0x94, 0x94, 0x94, 0x94, 0x1C, 0x1C, 0x1C, 0x1C, 0x94, 0x94, 0x94, 0x94, 0x0C, 0x0D, 0x2F, 0x0D,
    0xD3, 0xB5, 0x97, 0xB5, 0xD3, 0x3D, 0x1F, 0x3D, 0xD3, 0xB5, 0x97, 0xB5, 0xD3, 0x2D, 0x0E, 0x0E,
    0xD2, 0xD2, 0x96, 0x96, 0xD2, 0xD2, 0x1E, 0x1E, 0xD2, 0xD2, 0x96, 0x96, 0xD2, 0xD2, 0x0E, 0x0F,
    0x00, 0x22, 0x00, 0x66, 0x00, 0x22, 0x00, 0xEE, 0x00, 0x22, 0x00, 0x66, 0x00, 0x22, 0x00, 0xFE,
])

_KGM_MASK_V2_PREDEF = bytes([
    0xB8, 0xD5, 0x3D, 0xB2, 0xE9, 0xAF, 0x78, 0x8C, 0x83, 0x33, 0x71, 0x51, 0x76, 0xA0, 0xCD, 0x37,
    0x2F, 0x3E, 0x35, 0x8D, 0xA9, 0xBE, 0x98, 0xB7, 0xE7, 0x8C, 0x22, 0xCE, 0x5A, 0x61, 0xDF, 0x68,
    0x69, 0x89, 0xFE, 0xA5, 0xB6, 0xDE, 0xA9, 0x77, 0xFC, 0xC8, 0xBD, 0xBD, 0xE5, 0x6D, 0x3E, 0x5A,
    0x36, 0xEF, 0x69, 0x4E, 0xBE, 0xE1, 0xE9, 0x66, 0x1C, 0xF3, 0xD9, 0x02, 0xB6, 0xF2, 0x12, 0x9B,
    0x44, 0xD0, 0x6F, 0xB9, 0x35, 0x89, 0xB6, 0x46, 0x6D, 0x73, 0x82, 0x06, 0x69, 0xC1, 0xED, 0xD7,
    0x85, 0xC2, 0x30, 0xDF, 0xA2, 0x62, 0xBE, 0x79, 0x2D, 0x62, 0x62, 0x3D, 0x0D, 0x7E, 0xBE, 0x48,
    0x89, 0x23, 0x02, 0xA0, 0xE4, 0xD5, 0x75, 0x51, 0x32, 0x02, 0x53, 0xFD, 0x16, 0x3A, 0x21, 0x3B,
    0x16, 0x0F, 0xC3, 0xB2, 0xBB, 0xB3, 0xE2, 0xBA, 0x3A, 0x3D, 0x13, 0xEC, 0xF6, 0x01, 0x45, 0x84,
    0xA5, 0x70, 0x0F, 0x93, 0x49, 0x0C, 0x64, 0xCD, 0x31, 0xD5, 0xCC, 0x4C, 0x07, 0x01, 0x9E, 0x00,
    0x1A, 0x23, 0x90, 0xBF, 0x88, 0x1E, 0x3B, 0xAB, 0xA6, 0x3E, 0xC4, 0x73, 0x47, 0x10, 0x7E, 0x3B,
    0x5E, 0xBC, 0xE3, 0x00, 0x84, 0xFF, 0x09, 0xD4, 0xE0, 0x89, 0x0F, 0x5B, 0x58, 0x70, 0x4F, 0xFB,
    0x65, 0xD8, 0x5C, 0x53, 0x1B, 0xD3, 0xC8, 0xC6, 0xBF, 0xEF, 0x98, 0xB0, 0x50, 0x4F, 0x0F, 0xEA,
    0xE5, 0x83, 0x58, 0x8C, 0x28, 0x2C, 0x84, 0x67, 0xCD, 0xD0, 0x9E, 0x47, 0xDB, 0x27, 0x50, 0xCA,
    0xF4, 0x63, 0x63, 0xE8, 0x97, 0x7F, 0x1B, 0x4B, 0x0C, 0xC2, 0xC1, 0x21, 0x4C, 0xCC, 0x58, 0xF5,
    0x94, 0x52, 0xA3, 0xF3, 0xD3, 0xE0, 0x68, 0xF4, 0x00, 0x23, 0xF3, 0x5E, 0x0A, 0x7B, 0x93, 0xDD,
    0xAB, 0x12, 0xB2, 0x13, 0xE8, 0x84, 0xD7, 0xA7, 0x9F, 0x0F, 0x32, 0x4C, 0x55, 0x1D, 0x04, 0x36,
    0x52, 0xDC, 0x03, 0xF3, 0xF9, 0x4E, 0x42, 0xE9, 0x3D, 0x61, 0xEF, 0x7C, 0xB6, 0xB3, 0x93, 0x50,
])


def _kgm_build_f(K):
    """预计算 KGM 掩码辅助序列 F[k] = T1[k%272] ^ T2[(k>>4)%272] ^ F[k>>8]（k>=17）。"""
    if K < 0:
        return b""
    glen = K + 1
    G = bytes(_KGM_TABLE1[k % 272] ^ _KGM_TABLE2[(k >> 4) % 272] for k in range(4352))
    Gfull = (G * (glen // 4352 + 2))[:glen]
    out = bytearray(glen)
    first = min(256, glen)
    out[:first] = Gfull[:first]
    z = min(17, first)
    out[:z] = b"\x00" * z
    xor_tables = [bytes(i ^ v for i in range(256)) for v in range(256)]
    a = 1
    while (a << 8) < glen:
        k0 = a << 8
        end = min(k0 + 256, glen)
        out[k0:end] = Gfull[k0:end].translate(xor_tables[out[a]])
        a += 1
    return bytes(out)


def _decrypt_kgm(data, is_vpr):
    if is_vpr:
        if not data.startswith(_VPR_HEADER):
            raise DecryptError("不是有效的 VPR 文件（缺少文件头魔数）")
        desc = "酷狗 VPR"
    else:
        if not data.startswith(_KGM_HEADER):
            raise DecryptError("不是有效的 KGM 文件（缺少文件头魔数）")
        desc = "酷狗 KGM"
    if len(data) < 0x2C:
        raise DecryptError("酷狗加密文件过短")
    header_len = _u32le(data, 0x10)
    if header_len < 0x2C or header_len > len(data):
        raise DecryptError("酷狗加密文件头长度异常")
    key = data[0x1C:0x2C] + b"\x00"
    audio = data[header_len:]
    n = len(audio)
    if n == 0:
        raise DecryptError("酷狗加密文件不包含音频数据")

    F = _kgm_build_f((n - 1) >> 4)
    out = bytearray(n)
    pos = 0
    while pos < n:
        end = min(n, pos + _CHUNK)
        ln = end - pos
        # 掩码流：PRE[i % 272] ^ F[i >> 4]
        pre = _periodic_slice(_KGM_MASK_V2_PREDEF, pos, ln)
        k0 = pos >> 4
        k1 = ((end - 1) >> 4) + 1
        fb = F[k0:k1]
        st = bytearray((k1 - k0) << 4)
        for j in range(16):
            st[j::16] = fb
        off = pos - (k0 << 4)
        st = bytes(st[off:off + ln])
        mask = _xor_chunks(pre, st).translate(_NIBBLE_SWAP)
        # 密文先与 17 字节 key 异或，再做半字节交换
        ks = _periodic_slice(key, pos, ln)
        med = _xor_chunks(audio[pos:end], ks).translate(_NIBBLE_SWAP)
        chunk = _xor_chunks(med, mask)
        if is_vpr:
            chunk = _xor_chunks(chunk, _periodic_slice(_VPR_MASK_DIFF, pos, ln))
        out[pos:end] = chunk
        pos = end
    audio_out = bytes(out)
    return audio_out, sniff_audio_ext(audio_out, "mp3"), {}, desc


# ============================================================================
# 酷我音乐 KWM
# ============================================================================

_KWM_MAGIC1 = b"yeelion-kuwo-tme"
_KWM_MAGIC2 = b"yeelion-kuwo\x00\x00\x00\x00"
_KWM_PREDEF = b"MoOtOiTvINGwd2E6n0E1i7L5t2IoOoNk"


def _decrypt_kwm(data):
    if not (data.startswith(_KWM_MAGIC1) or data.startswith(_KWM_MAGIC2)):
        raise DecryptError("不是有效的 KWM 文件（缺少 yeelion-kuwo 文件头）")
    if len(data) < 0x400:
        raise DecryptError("KWM 文件过短")
    key_num = int.from_bytes(data[0x18:0x20], "little")
    s = str(key_num)
    if len(s) > 32:
        s = s[:32]
    elif len(s) < 32:
        s = (s * (32 // len(s) + 1))[:32]
    mask = bytes(_KWM_PREDEF[i] ^ ord(s[i]) for i in range(32))
    audio = _xor_with_periodic(data[0x400:], mask, 0)
    return audio, sniff_audio_ext(audio, "mp3"), {}, "酷我 KWM"


# ============================================================================
# 虾米音乐 XM
# ============================================================================

_XM_TYPE_MAP = {b" WAV": "wav", b"FLAC": "flac", b" MP3": "mp3", b" A4M": "m4a"}


def _decrypt_xm(data):
    if not data.startswith(b"ifmt") or data[8:12] != b"\xFE\xFE\xFE\xFE":
        raise DecryptError("不是有效的 XM 文件（缺少 ifmt 文件头）")
    ext = _XM_TYPE_MAP.get(data[4:8])
    if not ext:
        raise DecryptError("未知的 XM 子类型：%r" % (data[4:8],))
    if len(data) < 0x10:
        raise DecryptError("XM 文件过短")
    key = data[0xF]
    data_offset = data[0xC] | (data[0xD] << 8) | (data[0xE] << 16)
    out = bytearray(data[0x10:])
    if data_offset < len(out):
        table = bytes((((i - key) & 0xFF) ^ 0xFF) for i in range(256))
        out[data_offset:] = out[data_offset:].translate(table)
    return bytes(out), ext, {}, "虾米 XM"


# ============================================================================
# 咪咕音乐 MG3D（加密 WAV）
# ============================================================================

def _mg3d_sub(seg, key):
    out = bytearray(len(seg))
    kl = len(key)
    for i, b in enumerate(seg):
        out[i] = (b - key[i % kl]) & 0xFF
    return bytes(out)


def _decrypt_mg3d(data):
    header = data[:0x100]
    if len(header) < 0x100:
        raise DecryptError("MG3D 文件过短")
    found = None
    for i in range(0x20, 0x20 * 20, 0x20):
        pk = data[i:i + 0x20]
        if len(pk) < 0x20:
            break
        if not all((0x30 <= c <= 0x39) or (0x41 <= c <= 0x46) for c in pk):
            continue
        th = _mg3d_sub(header, pk)
        if th[:4] != b"RIFF" or th[8:16] != b"WAVEfmt ":
            continue
        fmt_size = int.from_bytes(th[0x10:0x14], "little")
        if fmt_size not in (16, 18, 40):
            continue
        first = 0x14 + fmt_size
        if first + 8 > len(th):
            continue
        if not all(0x20 <= c <= 0x7E for c in th[first:first + 4]):
            continue
        second = first + 8 + int.from_bytes(th[first + 4:first + 8], "little")
        if second <= len(header):
            if second + 4 > len(th) or not all(0x20 <= c <= 0x7E for c in th[second:second + 4]):
                continue
        found = pk
        break
    if found is None:
        raise DecryptError("MG3D 文件中未找到可用的解密密钥（文件可能已损坏）")
    out = bytearray(len(data))
    for j in range(32):
        table = bytes((i - found[j]) & 0xFF for i in range(256))
        out[j::32] = data[j::32].translate(table)
    return bytes(out), "wav", {}, "咪咕 MG3D"


# ============================================================================
# 汽水音乐 CENC（AES-CTR）加密音频
# ============================================================================

_SODA_SPADE_PREFIX = bytes([0xFA, 0x55])


def decode_soda_playauth(play_auth):
    """汽水音乐 PlayAuth（spade_a）→ 16 字节 AES-128 密钥。"""
    s = "".join((play_auth or "").split()).replace("-", "+").replace("_", "/")
    s += "=" * ((-len(s)) % 4)
    try:
        raw = base64.b64decode(s)
    except Exception:
        raise DecryptError("PlayAuth 不是有效的 Base64 字符串")
    if len(raw) < 3:
        raise DecryptError("PlayAuth 过短")
    padding = (raw[0] ^ raw[1] ^ raw[2]) - 48
    if padding < 0 or len(raw) < padding + 2:
        raise DecryptError("PlayAuth 填充长度无效")
    body = raw[1:len(raw) - padding]
    buff = _SODA_SPADE_PREFIX + bytes(body)
    tmp = bytearray(len(body))
    for i, b in enumerate(body):
        v = (b ^ buff[i]) - bin(i).count("1") - 0x15
        tmp[i] = v if v >= 0 else ((v % 255) + 255) % 255
    if not tmp:
        raise DecryptError("PlayAuth 解析失败（内容为空）")
    d = tmp[0]
    if 48 <= d <= 57:
        dl = d - 48
    elif 97 <= d <= 122:
        dl = d - 97 + 10
    else:
        raise DecryptError("PlayAuth 解析失败（长度字段无效）")
    end_index = 1 + (len(raw) - padding - 2) - dl
    if end_index <= 1 or end_index > len(tmp):
        raise DecryptError("PlayAuth 解析失败（密钥长度无效）")
    key_str = bytes(tmp[1:end_index]).decode("utf-8", "replace")
    if not re.fullmatch(r"[0-9a-fA-F]{32}", key_str):
        raise DecryptError("PlayAuth 解析失败（无法提取密钥）")
    return bytes.fromhex(key_str)


def _mp4_boxes(data, start, end):
    """读取 [start, end) 范围内的一层 MP4 box，返回 [(type, box_start, box_end, data_start), ...]。"""
    boxes = []
    p = start
    while p + 8 <= end:
        size = int.from_bytes(data[p:p + 4], "big")
        typ = data[p + 4:p + 8].decode("latin1")
        hdr = 8
        if size == 1:
            if p + 16 > end:
                break
            size = int.from_bytes(data[p + 8:p + 16], "big")
            hdr = 16
        elif size == 0:
            size = end - p
        if size < hdr or p + size > end:
            break
        boxes.append((typ, p, p + size, p + hdr))
        p += size
    return boxes


def _mp4_find(boxes, typ):
    for b in boxes:
        if b[0] == typ:
            return b
    return None


def _is_cenc_mp4(data):
    """是否为汽水音乐使用的 CENC 加密 MP4（enca 采样条目 + senc 盒）。"""
    if len(data) < 64:
        return False
    top = _mp4_boxes(data, 0, len(data))
    if not top or top[0][0] != "ftyp":
        return False
    moov = _mp4_find(top, "moov")
    if not moov:
        return False
    moov_data = data[moov[3]:moov[2]]
    return (b"enca" in moov_data) and (b"senc" in data)


def _decrypt_soda_cenc(data, key):
    """解密汽水音乐的 CENC（AES-128-CTR）加密 MP4，返回 (明文 mp4 字节, "m4a", {}, 描述)。"""
    if len(key) != 16:
        raise DecryptError("汽水音乐密钥必须是 16 字节（32 位十六进制）")
    top = _mp4_boxes(data, 0, len(data))
    moov = _mp4_find(top, "moov")
    if not moov:
        raise DecryptError("不是有效的 MP4 文件（缺少 moov 盒）")
    out = bytearray(data)
    state = {"codec": "mp4a", "decrypted": 0}

    def patch_stsd(stsd):
        s, e = stsd[3], stsd[2]
        idx = data.find(b"enca", s, e)
        if idx < 0:
            return
        if b"dfLa" in data[idx + 8:e]:
            state["codec"] = "fLaC"
            out[idx:idx + 4] = b"fLaC"
        else:
            state["codec"] = "mp4a"
            out[idx:idx + 4] = b"mp4a"

    def decrypt_one(off, size, iv):
        if size <= 0:
            return
        if off + size > len(data):
            raise DecryptError("MP4 样本偏移越界")
        counter = iv + bytes(16 - len(iv))
        out[off:off + size] = _aes_ctr_xor(key, counter, bytes(data[off:off + size]))
        state["decrypted"] += size

    if not any(b[0] == "moof" for b in top):
        # ---- 非分片 MP4：通过 stbl 样本表定位每个 sample ----
        trak = _mp4_find(_mp4_boxes(data, moov[3], moov[2]), "trak")
        if not trak:
            raise DecryptError("MP4 结构异常：缺少 trak")
        mdia = _mp4_find(_mp4_boxes(data, trak[3], trak[2]), "mdia")
        minf = mdia and _mp4_find(_mp4_boxes(data, mdia[3], mdia[2]), "minf")
        stbl = minf and _mp4_find(_mp4_boxes(data, minf[3], minf[2]), "stbl")
        if not stbl:
            raise DecryptError("MP4 结构异常：缺少 stbl")
        sb = _mp4_boxes(data, stbl[3], stbl[2])
        stsz = _mp4_find(sb, "stsz")
        stco = _mp4_find(sb, "stco") or _mp4_find(sb, "co64")
        stsc = _mp4_find(sb, "stsc")
        stsd = _mp4_find(sb, "stsd")
        senc = _mp4_find(sb, "senc")
        if not (stsz and stco and stsc):
            raise DecryptError("MP4 结构异常：缺少样本表（stsz/stco/stsc）")
        if not senc:
            raise DecryptError("未找到 senc 盒，无法确定加密样本的 IV")

        # stsz：version/flags(4) + sample_size(4) + sample_count(4) + 每样本大小
        p = stsz[3]
        fixed_size = _u32be(data, p + 4)
        sample_count = _u32be(data, p + 8)
        if fixed_size:
            sizes = [fixed_size] * sample_count
        else:
            sizes = []
            q = p + 12
            for _ in range(sample_count):
                sizes.append(_u32be(data, q))
                q += 4

        # stco / co64：chunk 偏移表
        p = stco[3]
        chunk_count = _u32be(data, p + 4)
        chunk_offsets = []
        q = p + 8
        for _ in range(chunk_count):
            if stco[0] == "stco":
                chunk_offsets.append(_u32be(data, q))
                q += 4
            else:
                chunk_offsets.append(int.from_bytes(data[q:q + 8], "big"))
                q += 8

        # stsc：{first_chunk, samples_per_chunk}
        p = stsc[3]
        stsc_count = _u32be(data, p + 4)
        stsc_entries = []
        q = p + 8
        for _ in range(stsc_count):
            stsc_entries.append((_u32be(data, q), _u32be(data, q + 4)))
            q += 12
        if not stsc_entries:
            raise DecryptError("MP4 结构异常：stsc 为空")

        def spc_for(c):
            spc = stsc_entries[0][1]
            for fc, n in stsc_entries:
                if c >= fc:
                    spc = n
                else:
                    break
            return spc

        samples = []
        si = 0
        for c in range(len(chunk_offsets)):
            spc = spc_for(c + 1)
            off = chunk_offsets[c]
            for _ in range(spc):
                if si >= len(sizes):
                    break
                samples.append((off, sizes[si]))
                off += sizes[si]
                si += 1
        if si != len(sizes):
            raise DecryptError("MP4 样本数量不一致（%d != %d）" % (si, len(sizes)))

        # senc：fullbox version/flags(4) + sample_count(4) + 每样本 IV（v0:8 字节，v1:16 字节）
        p = senc[3]
        vf = _u32be(data, p)
        flags = vf & 0xFFFFFF
        scount = _u32be(data, p + 4)
        p += 8
        iv_size = 16 if (vf >> 24) == 1 else 8
        ivs = []
        for _ in range(scount):
            ivs.append(bytes(data[p:p + iv_size]))
            p += iv_size
            if flags & 0x02:
                sub = int.from_bytes(data[p:p + 2], "big")
                p += 2 + sub * 6
        if len(ivs) != len(samples):
            raise DecryptError("senc IV 数量（%d）与样本数（%d）不一致" % (len(ivs), len(samples)))

        for i, (off, size) in enumerate(samples):
            decrypt_one(off, size, ivs[i])

        if stsd:
            patch_stsd(stsd)
    else:
        # ---- 分片式（moof + mdat）：按 ISO BMFF 规范解析每个 moof/traf ----
        for b in top:
            if b[0] != "moof":
                continue
            moof_start = b[1]
            for traf in [x for x in _mp4_boxes(data, b[3], b[2]) if x[0] == "traf"]:
                tb = _mp4_boxes(data, traf[3], traf[2])
                tfhd = _mp4_find(tb, "tfhd")
                trun = _mp4_find(tb, "trun")
                senc = _mp4_find(tb, "senc")
                if not (tfhd and trun):
                    raise DecryptError("分片式 MP4 缺少 tfhd/trun")
                # tfhd：fullbox 头(version/flags 4 + track_ID 4) 之后按 flags 取字段
                p = tfhd[3]
                tf_flags = _u32be(data, p) & 0xFFFFFF
                p += 8
                if tf_flags & 0x000001:
                    base = int.from_bytes(data[p:p + 8], "big")
                    p += 8
                else:
                    base = moof_start  # 规范：未给出 base_data_offset 时以 moof 首字节为基准
                if tf_flags & 0x000002:
                    p += 4
                if tf_flags & 0x000008:
                    p += 4
                default_size = 0
                if tf_flags & 0x000010:
                    default_size = _u32be(data, p)
                    p += 4
                if tf_flags & 0x000020:
                    p += 4

                # trun：0x1 data_offset, 0x4 first_sample_flags, 0x100 duration, 0x200 size,
                #       0x400 flags, 0x800 composition_time_offset
                q = trun[3]
                tr_flags = _u32be(data, q) & 0xFFFFFF
                scount = _u32be(data, q + 4)
                q += 8
                data_offset = 0
                if tr_flags & 0x000001:
                    data_offset = int.from_bytes(data[q:q + 4], "big", signed=True)
                    q += 4
                if tr_flags & 0x000004:
                    q += 4
                off = base + data_offset
                sample_sizes = []
                for _ in range(scount):
                    if tr_flags & 0x000100:
                        q += 4
                    if tr_flags & 0x000200:
                        sample_sizes.append(_u32be(data, q))
                        q += 4
                    else:
                        sample_sizes.append(default_size)
                    if tr_flags & 0x000400:
                        q += 4
                    if tr_flags & 0x000800:
                        q += 4
                ivs = []
                if senc:
                    r = senc[3]
                    vf = _u32be(data, r)
                    fl = vf & 0xFFFFFF
                    sc = _u32be(data, r + 4)
                    r += 8
                    iv_size = 16 if (vf >> 24) == 1 else 8
                    for _ in range(sc):
                        ivs.append(bytes(data[r:r + iv_size]))
                        r += iv_size
                        if fl & 0x02:
                            sub = int.from_bytes(data[r:r + 2], "big")
                            r += 2 + sub * 6
                for i in range(scount):
                    size = sample_sizes[i]
                    if not size:
                        continue
                    if i >= len(ivs):
                        raise DecryptError("分片式 MP4 缺少样本 IV")
                    decrypt_one(off, size, ivs[i])
                    off += size
        for t in _mp4_boxes(data, moov[3], moov[2]):
            if t[0] != "trak":
                continue
            mdia = _mp4_find(_mp4_boxes(data, t[3], t[2]), "mdia")
            if not mdia:
                continue
            minf = _mp4_find(_mp4_boxes(data, mdia[3], mdia[2]), "minf")
            if not minf:
                continue
            stbl = _mp4_find(_mp4_boxes(data, minf[3], minf[2]), "stbl")
            if not stbl:
                continue
            stsd = _mp4_find(_mp4_boxes(data, stbl[3], stbl[2]), "stsd")
            if stsd:
                patch_stsd(stsd)

    if state["decrypted"] == 0:
        raise DecryptError("汽水音乐 CENC 解密失败：没有解密出任何音频样本（密钥可能不正确）")
    desc = "汽水音乐 CENC/%s" % ("FLAC-in-MP4" if state["codec"] == "fLaC" else "AAC")
    return bytes(out), "m4a", {}, desc


# ============================================================================
# 汽水音乐 在线解析（公开接口，无需登录） 与 电脑版缓存自动解密
#
#   · 在线解析：支持粘贴汽水分享链接（qishui.douyin.com/s/...、music.douyin.com/qishui/share/track?...）、
#     曲目 ID 或关键词搜索；走汽水公开网页接口，免费曲目可直接拿到完整 m4a，
#     会员曲目公开接口只下发 30/60 秒试听片段（没有 PlayAuth）。
#   · 缓存自动解密：读取汽水音乐电脑版缓存目录（LunaCacheV2）里的 entries.db
#     （LMDB 格式，本工具用纯 Python 解析，不需要安装 lmdb 模块）拿到每条缓存的
#     spade（即 PlayAuth），再和同目录的 <chunkId>.bin 配对后自动解密。
# ============================================================================

_SODA_WEB_UA = ("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 "
                "(KHTML, like Gecko) Chrome/134.0.0.0 Safari/537.36")
_SODA_PC_UA = "LunaPC/3.5.2(412998333)"
_SODA_API = "https://api.qishui.com"
_SODA_SEO_URL = "https://beta-luna.douyin.com/luna/h5/seo_track"
_SODA_QUALITY_RANK = {"medium": 1, "higher": 2, "highest": 3, "lossless": 4, "hi_res": 4, "spatial": 4}
_SODA_TRACK_ID_PATTERNS = (
    re.compile(r"(?:^|[?&])track_id=(\d{10,})"),
    re.compile(r'"track_id"\s*:\s*"(\d{10,})"'),
    re.compile(r"(?:/|%2F)(?:track|song)(?:/|%2F)(\d{10,})"),
)


class SodaError(Exception):
    """汽水音乐在线解析或缓存读取失败。"""


def _http_open(url, headers=None, timeout=20):
    h = {"User-Agent": _SODA_WEB_UA, "Accept": "*/*"}
    if headers:
        h.update(headers)
    req = urllib.request.Request(url, headers=h)
    try:
        return urllib.request.urlopen(req, timeout=timeout)
    except urllib.error.HTTPError as e:
        raise SodaError("网络请求失败：HTTP %d（%s）" % (e.code, url.split("?")[0]))
    except Exception as e:
        raise SodaError("网络请求失败：%s（%s）" % (e, url.split("?")[0]))


def _http_get_bytes(url, headers=None, timeout=20, limit=None):
    resp = _http_open(url, headers, timeout)
    try:
        final = resp.geturl()
        data = resp.read(limit) if limit else resp.read()
        return final, data
    finally:
        try:
            resp.close()
        except Exception:
            pass


# ---------------------------------------------------------------- 曲目解析（在线）

def soda_extract_track_id(text):
    """从分享链接 / 分享文案 / 纯数字 ID 中提取汽水音乐曲目 ID；提取不到返回空串。"""
    text = (text or "").strip()
    if re.fullmatch(r"\d{10,25}", text):
        return text
    cands = [text]
    try:
        dec = urllib.parse.unquote(text)
        if dec != text:
            cands.append(dec)
    except Exception:
        pass
    for c in cands:
        for rx in _SODA_TRACK_ID_PATTERNS:
            m = rx.search(c)
            if m:
                return m.group(1)
    return ""


def soda_resolve_track_id(link_or_id, timeout=20):
    """把分享短链 / 链接 / 曲目 ID 统一解析成 track_id。"""
    tid = soda_extract_track_id(link_or_id)
    if tid:
        return tid
    t = (link_or_id or "").strip()
    if not re.match(r"https?://", t):
        raise SodaError("无法识别汽水音乐曲目：请粘贴分享链接（例如 https://qishui.douyin.com/s/xxxx/）或曲目 ID")
    final, body = _http_get_bytes(t, headers={"User-Agent": _SODA_WEB_UA}, timeout=timeout,
                                 limit=2 * 1024 * 1024)
    tid = soda_extract_track_id(final) or soda_extract_track_id(body.decode("utf-8", "replace"))
    if not tid:
        raise SodaError("打不开这个链接，或链接里没有汽水音乐曲目 ID：%s" % t)
    return tid


def _soda_fetch_seo(track_id, timeout=20):
    q = urllib.parse.urlencode({"track_id": track_id, "device_platform": "web"})
    url = _SODA_SEO_URL + "?" + q
    _, body = _http_get_bytes(url, headers={"User-Agent": _SODA_WEB_UA, "Accept": "application/json"},
                              timeout=timeout)
    try:
        data = json.loads(body.decode("utf-8", "replace"))
    except Exception:
        raise SodaError("汽水接口返回的内容无法解析")
    if data.get("status_code") not in (0, None):
        msg = ((data.get("status_info") or {}).get("status_msg") or "未知错误")
        raise SodaError("汽水公开接口没有这首歌的数据（%s）：可能已下架、版权受限，或该曲目只对登录用户开放" % msg)
    return data


def _soda_fetch_player_info(url, timeout=20):
    """请求 track_player.url_player_info，返回音质列表（可能为空）。"""
    if not url:
        return []
    try:
        _, body = _http_get_bytes(url, headers={"User-Agent": _SODA_WEB_UA}, timeout=timeout)
        j = json.loads(body.decode("utf-8", "replace"))
    except Exception:
        return []
    out = []
    for e in (((j.get("Result") or {}).get("Data") or {}).get("PlayInfoList") or []):
        if not isinstance(e, dict):
            continue
        u = (e.get("MainPlayUrl") or e.get("BackupPlayUrl") or "").strip()
        if not u:
            continue
        out.append({
            "url": u,
            "play_auth": str(e.get("PlayAuth") or "").strip(),
            "quality": str(e.get("Quality") or "").strip(),
            "format": str(e.get("Format") or "m4a").strip(),
            "bitrate": int(e.get("Bitrate") or 0),
            "size": int(e.get("Size") or 0),
            "duration": float(e.get("Duration") or 0),
        })
    return out


def _soda_video_model_streams(raw):
    """解析 track_player.video_model（可能是 JSON 字符串）里的音频流列表。"""
    text = raw
    for _ in range(3):
        if isinstance(text, str):
            s = text.strip()
            if s.startswith('"'):
                try:
                    text = json.loads(s)
                    continue
                except Exception:
                    break
            try:
                text = json.loads(s)
            except Exception:
                return []
            break
        break
    if not isinstance(text, dict):
        return []
    out = []
    for e in (text.get("video_list") or []):
        if not isinstance(e, dict):
            continue
        u = (e.get("main_url") or e.get("backup_url") or "").strip()
        if not u:
            continue
        meta = e.get("video_meta") or {}
        gear = str(e.get("gear_des_key") or "")
        q = str(meta.get("quality") or "")
        if not q:
            m = re.search(r"5:([a-z_]+)", gear)
            q = m.group(1) if m else ""
        pa = ""
        for k in ("play_auth", "PlayAuth", "spade_a", "spadeA"):
            if e.get(k):
                pa = str(e.get(k)).strip()
                break
        out.append({
            "url": u,
            "play_auth": pa,
            "quality": q,
            "format": str(meta.get("vtype") or "m4a").strip(),
            "bitrate": int(meta.get("bitrate") or 0),
            "size": int(meta.get("size") or 0),
            "duration": float(text.get("video_duration") or 0),
        })
    return out


def soda_resolve_track(link_or_id, timeout=20):
    """解析汽水曲目：返回歌名/歌手/专辑/时长/是否会员/是否仅试听/可用音频流列表。"""
    tid = soda_resolve_track_id(link_or_id, timeout)
    data = _soda_fetch_seo(tid, timeout)
    tr = (data.get("seo_track") or {}).get("track") or {}
    tp = data.get("track_player") or {}
    artists = []
    for a in (tr.get("artists") or []):
        if isinstance(a, dict) and a.get("name"):
            artists.append(str(a["name"]))
    album = tr.get("album") or {}
    cover = ""
    urls = (album.get("url_cover") or {}).get("urls") or []
    if urls:
        cover = urls[0]
    li = tr.get("label_info") or {}
    vip = bool(li.get("only_vip_playable"))
    dur_ms = float(tr.get("duration") or 0)
    streams = []
    seen = set()

    def add(items):
        for s in items:
            key = (s.get("quality"), s.get("bitrate"), s.get("url", "")[:60])
            if key in seen or not s.get("url"):
                continue
            seen.add(key)
            streams.append(s)

    add(_soda_video_model_streams(tp.get("video_model")))
    add(_soda_fetch_player_info(tp.get("url_player_info") or "", timeout))
    if not streams:
        raise SodaError("没有拿到可播放的音频地址（汽水接口可能有变化，或该曲目受限）")
    best_dur = max(s["duration"] for s in streams)
    full_dur = dur_ms / 1000.0 if dur_ms else best_dur
    preview = bool(dur_ms and best_dur and best_dur < full_dur - 1.5)
    name = str(tr.get("name") or tid).strip()
    return {
        "track_id": tid,
        "name": name,
        "artist": " / ".join(artists),
        "album": str(album.get("name") or ""),
        "cover": cover,
        "duration": full_dur,
        "vip": vip,
        "preview": preview,
        "preview_duration": best_dur if preview else 0.0,
        "streams": streams,
    }


def _soda_pick_stream(streams, quality="best"):
    """按音质偏好挑选音频流。quality: best / highest / higher / medium。"""
    def rank(s):
        return (_SODA_QUALITY_RANK.get(str(s.get("quality") or "").lower(), 0), int(s.get("bitrate") or 0))

    ordered = sorted(streams, key=rank, reverse=True)
    q = (quality or "best").lower()
    if q in ("", "best", "auto"):
        return ordered[0]
    target = _SODA_QUALITY_RANK.get(q, 3)
    lower = [s for s in ordered if _SODA_QUALITY_RANK.get(str(s.get("quality") or "").lower(), 0) <= target]
    return (lower or ordered)[0]


def soda_search(keyword, limit=15, timeout=20):
    """汽水音乐关键词搜索（公开网页接口，无需登录）。返回 [{id,title,artist,album,duration,vip,preview,type}]。"""
    kw = (keyword or "").strip()
    if not kw:
        return []
    params = {
        "q": kw, "cursor": "0", "count": str(max(5, limit)),
        "search_id": str(uuid.uuid4()), "search_method": "input",
        "debug_params": "", "from_search_id": "", "search_scene": "",
        "aid": "386088", "device_platform": "web", "channel": "pc_web",
    }
    url = _SODA_API + "/luna/pc/search/all?" + urllib.parse.urlencode(params)
    _, body = _http_get_bytes(url, headers={"User-Agent": _SODA_WEB_UA, "Accept": "application/json"},
                              timeout=timeout)
    try:
        data = json.loads(body.decode("utf-8", "replace"))
    except Exception:
        raise SodaError("汽水搜索接口返回的内容无法解析")
    hits = []
    groups = data.get("result_groups") or []
    for g in groups:
        if not isinstance(g, dict) or g.get("id") != "tracks":
            continue
        for item in (g.get("data") or []):
            t = ((item.get("entity") or {}).get("track") or {}) if isinstance(item, dict) else {}
            tid = str(t.get("id") or "")
            if not tid:
                continue
            li = t.get("label_info") or {}
            hits.append({
                "id": tid,
                "title": str(t.get("name") or ""),
                "artist": " / ".join(a.get("name") or "" for a in (t.get("artists") or [])
                                    if isinstance(a, dict) and a.get("name")),
                "album": str((t.get("album") or {}).get("name") or ""),
                "duration": float(t.get("duration") or 0) / 1000.0,
                "vip": bool(li.get("only_vip_playable")),
                "preview": bool(t.get("preview")),
                "type": "track",
            })
    if not hits:
        # 备用：搜索联想接口（只给标题与 ID）
        q = urllib.parse.urlencode({
            "aid": "386088", "app_name": "luna_pc", "region": "cn", "geo_region": "cn", "os_region": "cn",
            "sim_region": "", "device_id": "3753066532709850", "cdid": "", "iid": "3753066532713946",
            "version_name": "3.5.2", "version_code": "30050200", "channel": "official",
            "build_mode": "master", "network_carrier": "", "ac": "wifi", "tz_name": "Asia/Shanghai",
            "resolution": "", "device_platform": "windows", "device_type": "Windows",
            "os_version": "Windows 10", "fp": "3753066532709850", "q": kw, "sug_scene": "main",
            "sug_search_id": str(uuid.uuid4()),
        })
        _, body = _http_get_bytes(_SODA_API + "/luna/pc/sug?" + q,
                                  headers={"User-Agent": _SODA_PC_UA, "Accept": "application/json"},
                                  timeout=timeout)
        try:
            sug = json.loads(body.decode("utf-8", "replace")).get("sugs") or []
        except Exception:
            sug = []
        for s in sug:
            t = ((s.get("entity") or {}).get("track") or {}) if isinstance(s, dict) else {}
            tid = str(t.get("id") or "")
            if tid:
                hits.append({"id": tid, "title": str(s.get("suggestion") or ""), "artist": "", "album": "",
                             "duration": 0.0, "vip": False, "preview": False, "type": "track"})
    return hits[:limit]


def soda_download_stream(stream, timeout=90):
    """下载一条音频流；若为 CENC 加密流且带 play_auth 则自动解密。返回 (bytes, ext, desc)。"""
    _, data = _http_get_bytes(stream["url"], headers={"User-Agent": _SODA_WEB_UA}, timeout=timeout)
    if len(data) < 16 or data[4:8] != b"ftyp":
        raise SodaError("下载到的不是有效的音频（可能链接已过期或需要登录）")
    if _is_cenc_mp4(data):
        pa = (stream.get("play_auth") or "").strip()
        if not pa:
            raise SodaError("该音频是 CENC 加密流，但公开接口没有给出 PlayAuth，无法解密")
        key = decode_soda_playauth(pa)
        audio, ext, _, desc = _decrypt_soda_cenc(data, key)
        return audio, ext, desc
    ext = (stream.get("format") or "m4a").lower()
    if ext == "flac":
        ext = "m4a"
    return data, ext, "汽水音乐（明文 m4a）"


def _soda_unique_path(out_dir, base, ext, overwrite=False):
    p = os.path.join(out_dir, base + "." + ext)
    if overwrite or not os.path.exists(p):
        return p
    for i in range(2, 1000):
        p2 = os.path.join(out_dir, "%s (%d).%s" % (base, i, ext))
        if not os.path.exists(p2):
            return p2
    return p


def soda_get_track(link_or_id, out_dir, quality="best", overwrite=False, tag=True, timeout=20):
    """汽水在线取歌：解析曲目 → 下载最优音质 → （必要时解密）→ 写入输出目录。返回结果字典。"""
    info = soda_resolve_track(link_or_id, timeout)
    stream = _soda_pick_stream(info["streams"], quality)
    audio, ext, desc = soda_download_stream(stream)
    if not os.path.isdir(out_dir):
        os.makedirs(out_dir, exist_ok=True)
    artist = (info.get("artist") or "").strip()
    title = (info.get("name") or info["track_id"]).strip()
    base = ("%s - %s" % (artist, title)) if artist else title
    if info["preview"]:
        base += "（试听%d秒）" % int(round(info["preview_duration"] or stream.get("duration") or 0))
    base = _sanitize_filename(base)
    out_path = _soda_unique_path(out_dir, base, ext, overwrite)
    with open(out_path, "wb") as f:
        f.write(audio)
    tagged = False
    if tag and ext in ("m4a", "mp4") and _mutagen_available():
        tagged = _write_tags(out_path, "m4a", {"title": title, "artists": artist, "album": info.get("album") or ""})
    return {
        "out_path": out_path, "size": len(audio), "ext": ext, "desc": desc,
        "info": info, "stream": stream, "tagged": tagged,
    }


# ---------------------------------------------------------------- 电脑版缓存（entries.db + *.bin）

def soda_default_cache_dir():
    """汽水音乐电脑版默认缓存目录（Windows: %APPDATA%\\SodaMusic\\LunaCacheV2）。"""
    cands = []
    appdata = os.environ.get("APPDATA")
    if appdata:
        cands.append(os.path.join(appdata, "SodaMusic", "LunaCacheV2"))
    home = os.path.expanduser("~")
    cands.append(os.path.join(home, "AppData", "Roaming", "SodaMusic", "LunaCacheV2"))
    cands.append(os.path.join(home, "Library", "Application Support", "SodaMusic", "LunaCacheV2"))
    for c in cands:
        if os.path.isfile(os.path.join(c, "entries.db")):
            return c
    return cands[0] if cands else ""


def _lmdb_read_main_db(path):
    """纯 Python 读取标准 LMDB 文件的主库键值对（4KB 页；支持叶页 / 分支页 / 溢出页）。

    返回 [(key_bytes, value_bytes), ...]。仅用于读取汽水缓存 entries.db 这类普通键值库。
    """
    with open(path, "rb") as f:
        data = f.read()
    PS = 4096
    npages = len(data) // PS
    if npages < 2:
        raise ValueError("文件太小，不是有效的 LMDB 数据库")
    best = None
    for pno in (0, 1):
        off = pno * PS
        ms = off + 16
        magic, _ver = struct.unpack_from("<II", data, ms)
        if magic != 0xBEEFC0DE:
            continue
        db1 = ms + 24 + 48          # meta 头 24 字节，跳过 free DB（48 字节）后是主库 MDB_db
        txnid = struct.unpack_from("<Q", data, db1 + 56)[0]
        entries = struct.unpack_from("<Q", data, db1 + 32)[0]
        root = struct.unpack_from("<Q", data, db1 + 40)[0]
        if best is None or txnid > best[0]:
            best = (txnid, root, entries)
    if best is None:
        raise ValueError("不是有效的 LMDB 文件（meta 页标识不匹配）")
    _txnid, root, _nentries = best
    out = []
    visited = set()

    def read_overflow(pgno, vlen):
        parts = []
        first = True
        remain = vlen
        while remain > 0 and 0 < pgno < npages:
            if pgno in visited:
                break
            visited.add(pgno)
            pg = data[pgno * PS:(pgno + 1) * PS]
            start = 16 if first else 0
            take = min(remain, PS - start)
            parts.append(pg[start:start + take])
            remain -= take
            pgno += 1
            first = False
        return b"".join(parts)

    def walk(pgno, depth=0):
        if depth > 32 or not (0 < pgno < npages) or pgno in visited:
            return
        visited.add(pgno)
        pg = data[pgno * PS:(pgno + 1) * PS]
        flags = struct.unpack_from("<H", pg, 10)[0]
        lower = struct.unpack_from("<H", pg, 12)[0]
        cnt = max(0, (lower - 16) // 2)
        if flags & 0x0002:          # P_LEAF
            for i in range(cnt):
                ptr = struct.unpack_from("<H", pg, 16 + 2 * i)[0]
                if ptr + 8 > PS:
                    continue
                lo, hi, nf, ks = struct.unpack_from("<HHHH", pg, ptr)
                key = pg[ptr + 8:ptr + 8 + ks]
                vlen = lo | (hi << 16)
                if nf & 0x0001:      # F_BIGDATA：值在后续连续的溢出页里
                    opg = struct.unpack_from("<Q", pg, ptr + 8 + ks)[0]
                    val = read_overflow(opg, vlen)
                else:
                    val = pg[ptr + 8 + ks:ptr + 8 + ks + vlen]
                out.append((bytes(key), bytes(val)))
        elif flags & 0x0001:        # P_BRANCH
            for i in range(cnt):
                ptr = struct.unpack_from("<H", pg, 16 + 2 * i)[0]
                if ptr + 4 > PS:
                    continue
                lo, hi = struct.unpack_from("<HH", pg, ptr)
                walk(lo | (hi << 16), depth + 1)

    walk(root)
    return out


def _soda_json_objects_scan(text):
    """备用：从原始文本中逐个抠出 {...} JSON 对象（用于非标准 LMDB 页结构）。"""
    dec = json.JSONDecoder()
    res = []
    pos = 0
    n = len(text)
    while pos < n:
        i = text.find('{"', pos)
        if i < 0:
            break
        try:
            obj, end = dec.raw_decode(text[i:])
            if isinstance(obj, dict):
                res.append(obj)
            pos = i + max(1, end)
        except Exception:
            pos = i + 1
    return res


def _soda_norm_cache_entry(v):
    """把 entries.db 里的一条值规整成统一字段；不是缓存条目则返回 None。"""
    if isinstance(v, (bytes, bytearray)):
        try:
            v = bytes(v).decode("utf-8")
        except Exception:
            return None
    if isinstance(v, str):
        try:
            v = json.loads(v)
        except Exception:
            return None
    if not isinstance(v, dict):
        return None
    info = v.get("info") if isinstance(v.get("info"), dict) else {}

    def pick(*names):
        for n in names:
            for src in (v, info):
                val = src.get(n)
                if val not in (None, ""):
                    return val
        return ""

    chunk = pick("chunkId", "chunk_id")
    res_id = pick("resourceId", "resource_id")
    spade = pick("spade", "spade_a", "spadeA", "playAuth", "play_auth", "PlayAuth")
    if not (chunk or res_id or spade):
        return None
    is_prev = pick("isPreview", "is_preview")
    if isinstance(is_prev, str):
        is_prev = is_prev.strip().lower() in ("true", "1", "yes")
    try:
        size = int(pick("size", "Size") or 0)
    except Exception:
        size = 0
    return {
        "resourceId": str(res_id or ""),
        "chunkId": str(chunk or ""),
        "trackId": str(pick("trackId", "track_id", "TrackId") or ""),
        "quality": str(pick("quality", "Quality") or ""),
        "isPreview": bool(is_prev),
        "spade": str(spade or ""),
        "size": size,
    }


def soda_read_cache_entries(cache_dir):
    """读取汽水音乐电脑版缓存目录的 entries.db，返回 (缓存目录, 条目列表)。"""
    if not cache_dir:
        raise SodaError("没有指定汽水音乐缓存目录")
    cache_dir = os.path.abspath(os.path.expanduser(cache_dir))
    if os.path.isfile(cache_dir):
        cache_dir = os.path.dirname(cache_dir)
    db_path = os.path.join(cache_dir, "entries.db")
    if not os.path.isfile(db_path):
        alt = os.path.join(cache_dir, "LunaCacheV2", "entries.db")
        if os.path.isfile(alt):
            cache_dir = os.path.dirname(alt)
            db_path = alt
        else:
            raise SodaError("找不到 entries.db：%s\n请选择汽水音乐电脑版的缓存目录 LunaCacheV2（默认在 "
                            "%%APPDATA%%\\SodaMusic\\LunaCacheV2）" % cache_dir)
    raw_pairs = []
    err = None
    try:
        raw_pairs = _lmdb_read_main_db(db_path)
    except Exception as e:
        err = e
    entries = []
    for _k, val in raw_pairs:
        e = _soda_norm_cache_entry(val)
        if e:
            entries.append(e)
    if not entries:
        try:
            with open(db_path, "rb") as f:
                txt = f.read().decode("utf-8", "ignore")
            for obj in _soda_json_objects_scan(txt):
                e = _soda_norm_cache_entry(obj)
                if e:
                    entries.append(e)
        except Exception:
            pass
    uniq = {}
    for e in entries:
        key = e["resourceId"] or ((e["chunkId"] + "|" + e["quality"]) if e["chunkId"] else (e["spade"] + "|" + e["trackId"]))
        prev = uniq.get(key)
        if prev is None or (not prev.get("spade") and e.get("spade")):
            uniq[key] = e
    entries = list(uniq.values())
    if not entries:
        raise SodaError("entries.db 里没有读到缓存条目%s" % ("（%s）" % err if err else ""))
    return cache_dir, entries


def soda_decrypt_cache(cache_dir, out_dir=None, overwrite=False, on_event=None):
    """扫描汽水音乐电脑版缓存目录：entries.db 里的 spade（PlayAuth） + <chunkId>.bin → 解密输出。

    on_event(dict) 可选，字段：index,total,status(ok|skip|fail),name,out,size,desc,msg
    返回汇总 dict：total, ok, skip, fail, out_dir, items
    """
    cache_dir, entries = soda_read_cache_entries(cache_dir)
    if not out_dir:
        out_dir = os.path.join(cache_dir, "解密输出")
    if not os.path.isdir(out_dir):
        os.makedirs(out_dir, exist_ok=True)
    summary = {"total": len(entries), "ok": 0, "skip": 0, "fail": 0, "out_dir": out_dir, "items": []}
    total = len(entries)

    def emit(ev):
        summary["items"].append(ev)
        if on_event:
            try:
                on_event(ev)
            except Exception:
                pass

    for idx, e in enumerate(entries, 1):
        chunk = e["chunkId"]
        spade = e["spade"]
        base_name = e["trackId"] or e["resourceId"] or chunk or ("cache_%d" % idx)
        if e["quality"]:
            base_name = "%s_%s" % (base_name, e["quality"])
        base_name = _sanitize_filename(base_name)
        src = os.path.join(cache_dir, chunk + ".bin") if chunk else ""
        if not src or not os.path.isfile(src):
            summary["skip"] += 1
            emit({"index": idx, "total": total, "status": "skip", "name": (chunk + ".bin") if chunk else base_name,
                  "out": "", "size": 0, "desc": "", "msg": "找不到对应的缓存文件（%s.bin）" % (chunk or "?")})
            continue
        try:
            with open(src, "rb") as f:
                data = f.read()
            if len(data) < 16 or data[4:8] != b"ftyp":
                raise SodaError("不是 MP4/M4A 容器（可能缓存不完整）")
            if _is_cenc_mp4(data):
                if not spade:
                    raise SodaError("缺少 PlayAuth（entries.db 里这条记录的 spade 为空）")
                key = decode_soda_playauth(spade)
                audio, ext, _info, desc = _decrypt_soda_cenc(data, key)
            else:
                audio, ext, desc = data, "m4a", "汽水缓存（未加密）"
            out_path = os.path.join(out_dir, base_name + "." + ext)
            if os.path.exists(out_path) and not overwrite:
                summary["skip"] += 1
                emit({"index": idx, "total": total, "status": "skip", "name": chunk + ".bin",
                      "out": out_path, "size": 0, "desc": desc, "msg": "输出已存在（加 --overwrite 可覆盖）"})
                continue
            with open(out_path, "wb") as f:
                f.write(audio)
            summary["ok"] += 1
            emit({"index": idx, "total": total, "status": "ok", "name": chunk + ".bin", "out": out_path,
                  "size": len(audio), "desc": desc, "msg": ""})
        except DecryptError as ex:
            summary["fail"] += 1
            emit({"index": idx, "total": total, "status": "fail", "name": (chunk or base_name) + ".bin",
                  "out": "", "size": 0, "desc": "", "msg": str(ex)})
        except Exception as ex:
            summary["fail"] += 1
            emit({"index": idx, "total": total, "status": "fail", "name": (chunk or base_name) + ".bin",
                  "out": "", "size": 0, "desc": "", "msg": "%s: %s" % (type(ex).__name__, ex)})
    return summary


# ============================================================================
# 调度：根据文件头 / 扩展名选择解密方式
# ============================================================================

def decrypt_data(data, ext_hint="", soda_key=None):
    """返回 (audio_bytes, out_ext, info_dict, desc)。soda_key 为汽水音乐 16 字节 AES 密钥（可选）。"""
    ext = (ext_hint or "").lower().lstrip(".")

    # --- 先按文件头魔数识别（不依赖扩展名） ---
    if data.startswith(_NCM_MAGIC):
        return _decrypt_ncm(data)
    if data.startswith(_VPR_HEADER):
        return _decrypt_kgm(data, True)
    if data.startswith(_KGM_HEADER):
        return _decrypt_kgm(data, False)
    if data.startswith(_KWM_MAGIC1) or data.startswith(_KWM_MAGIC2):
        return _decrypt_kwm(data)
    if data.startswith(b"ifmt") and data[8:12] == b"\xFE\xFE\xFE\xFE":
        return _decrypt_xm(data)

    # --- 按扩展名分派 ---
    if ext == "ncm":
        raise DecryptError("NCM 文件头无效，文件可能已损坏")
    if ext == "uc":
        return _decrypt_uc(data)
    if ext == "kwm":
        raise DecryptError("不是有效的 KWM 文件（缺少 yeelion-kuwo 文件头）")
    if ext == "xm":
        raise DecryptError("不是有效的 XM 文件（缺少 ifmt 文件头）")
    if ext in ("kgm", "kgma", "vpr"):
        raise DecryptError("不是有效的酷狗 KGM/VPR 文件（缺少文件头魔数）")
    if ext == "mg3d":
        return _decrypt_mg3d(data)
    if ext in ("tm2", "tm6"):
        out = b"\x00\x00\x00\x20ftyp" + data[8:]
        return out, "m4a", {}, "QQ音乐 TM"
    if ext in ("tm0", "tm3"):
        return data, sniff_audio_ext(data, "mp3"), {}, "QQ音乐 TM"
    if ext == "cache":
        return _decrypt_qmc_cache(data)
    if ext == "ofl_en":
        raise DecryptError("JOOX（.ofl_en）格式需要客户端 UUID，本工具暂不支持")
    if ext == "kgg":
        raise DecryptError("酷狗 KGG 新格式需要客户端密钥库（kgmusic.db / mggkey），本工具暂不支持")
    if ext in _QMC_EXTS or (ext.startswith("qmc") and ext[3:].isdigit()):
        return _decrypt_qmc(data, ext)

    # --- 汽水音乐 CENC 加密 MP4（电脑版缓存 / 加密音频文件） ---
    if _is_cenc_mp4(data):
        if not soda_key:
            raise DecryptError("检测到汽水音乐 CENC 加密音频，需要密钥：请加 --playauth <PlayAuth字符串> 或 --soda-key <32位十六进制密钥>")
        return _decrypt_soda_cenc(data, soda_key)
    if ext == "mdl":
        raise DecryptError("汽水音乐 Android 版 .mdl 为客户端私有缓存格式，暂不支持离线直接解密；"
                           "请使用汽水音乐电脑版缓存的加密音频（CENC MP4）+ --playauth 解密")

    # --- 已经是标准音频？ ---
    raw_ext = sniff_audio_ext(data, "")
    if raw_ext:
        raise NotEncrypted(raw_ext)
    raise DecryptError("不支持的加密格式（扩展名：.%s）" % ext if ext else "无法识别的文件格式")


# ============================================================================
# 可选：用 mutagen 写入网易云 NCM 内嵌的歌曲信息与封面
# ============================================================================

def _mutagen_available():
    try:
        import importlib.util
        return importlib.util.find_spec("mutagen") is not None
    except Exception:
        return False


def _write_tags(path, ext, info):
    try:
        if ext == "mp3":
            from mutagen.id3 import ID3, ID3NoHeaderError, TIT2, TPE1, TALB, APIC
            try:
                tags = ID3(path)
            except ID3NoHeaderError:
                tags = ID3()
            if info.get("title"):
                tags.add(TIT2(encoding=3, text=info["title"]))
            if info.get("artists"):
                tags.add(TPE1(encoding=3, text=info["artists"]))
            if info.get("album"):
                tags.add(TALB(encoding=3, text=info["album"]))
            cover = info.get("cover") or b""
            if cover:
                mime = "image/png" if cover.startswith(b"\x89PNG") else "image/jpeg"
                tags.add(APIC(encoding=3, mime=mime, type=3, desc="Cover", data=cover))
            tags.save(path)
            return True
        if ext == "flac":
            from mutagen.flac import FLAC, Picture
            f = FLAC(path)
            if info.get("title"):
                f["title"] = info["title"]
            if info.get("artists"):
                f["artist"] = info["artists"]
            if info.get("album"):
                f["album"] = info["album"]
            cover = info.get("cover") or b""
            if cover:
                pic = Picture()
                pic.type = 3
                pic.mime = "image/png" if cover.startswith(b"\x89PNG") else "image/jpeg"
                pic.data = cover
                f.clear_pictures()
                f.add_picture(pic)
            f.save()
            return True
        if ext in ("m4a", "mp4"):
            from mutagen.mp4 import MP4, MP4Cover
            try:
                f = MP4(path)
            except Exception:
                return False
            if info.get("title"):
                f["\xa9nam"] = [info["title"]]
            if info.get("artists"):
                f["\xa9ART"] = [info["artists"]]
            if info.get("album"):
                f["\xa9alb"] = [info["album"]]
            cover = info.get("cover") or b""
            if cover:
                fmt = MP4Cover.FORMAT_PNG if cover.startswith(b"\x89PNG") else MP4Cover.FORMAT_JPEG
                f["covr"] = [MP4Cover(cover, imageformat=fmt)]
            f.save()
            return True
    except Exception:
        return False
    return False


# ============================================================================
# 音频品质识别（纯标准库解析文件头）与格式转换（调用 ffmpeg 转码）
#   品质档位：普通（<160kbps）/ 高品（160~255kbps）/ 优品（>=256kbps）/ 无损
#   对应格式：普通/高品/优品 → MP3 128 / 192 / 320kbps；无损 → FLAC（或 WAV）
# ============================================================================

QUALITY_TIER_NAMES = {"normal": "普通", "high": "高品", "excellent": "优品", "lossless": "无损", "unknown": "未知"}
QUALITY_TIER_RANK = {"unknown": 0, "normal": 1, "high": 2, "excellent": 3, "lossless": 4}
AUDIO_FORMATS = ("mp3", "wav", "flac", "m4a", "aac", "ogg", "opus")
PLAIN_AUDIO_EXTS = ("mp3", "wav", "flac", "m4a", "mp4", "aac", "ogg", "opus", "wma", "ape", "aiff", "aif", "dsf", "dff", "wv")

# 各输出格式在不同品质档位下的目标码率（kbps）；无损档对 mp3/aac 等有损格式取最高码率
LOSSY_BITRATES = {
    "mp3": {"normal": 128, "high": 192, "excellent": 320, "lossless": 320},
    "m4a": {"normal": 96, "high": 160, "excellent": 256, "lossless": 320},
    "aac": {"normal": 96, "high": 160, "excellent": 256, "lossless": 320},
    "ogg": {"normal": 128, "high": 160, "excellent": 256, "lossless": 320},
    "opus": {"normal": 128, "high": 160, "excellent": 256, "lossless": 256},
}


def _tier_from_bitrate(kbps, fmt=""):
    """按实际码率归档品质档位（不同编码器码率效率不同，阈值按格式微调）。"""
    if not kbps or kbps <= 0:
        return "unknown"
    f = (fmt or "").lower()
    if f in ("aac", "m4a"):
        t_normal, t_excellent = 134, 220   # AAC 128k≈普通，160~192k≈高品，256k+≈优品
    elif f in ("ogg", "vorbis"):
        t_normal, t_excellent = 128, 200   # Vorbis q5≈160k→实际约 140~160k 归高品
    elif f == "opus":
        t_normal, t_excellent = 112, 200   # Opus 96k≈普通，128~160k≈高品，256k≈优品
    else:
        t_normal, t_excellent = 160, 256   # MP3：128k 普通 / 192k 高品 / 320k 优品
    if kbps < t_normal:
        return "normal"
    if kbps < t_excellent:
        return "high"
    return "excellent"


def _fmt_sr(sr):
    if not sr:
        return ""
    if sr % 1000 == 0:
        return "%dkHz" % (sr // 1000)
    return "%.1fkHz" % (sr / 1000.0)


def _quality_result(container, codec, lossless, bitrate, sample_rate, bit_depth, channels, duration, fmt_label=""):
    """统一组装品质识别结果 dict。"""
    if lossless:
        tier = "lossless"
    else:
        fmt_hint = codec if codec in ("aac", "vorbis", "opus") else container
        tier = _tier_from_bitrate(bitrate, fmt_hint)
    label = fmt_label or (codec or container or "?").upper()
    parts = [QUALITY_TIER_NAMES[tier], "·", label]
    if sample_rate:
        parts.append(_fmt_sr(sample_rate))
    if bit_depth and lossless:
        parts.append("%dbit" % bit_depth)
    if bitrate:
        parts.append("%dkbps" % int(round(bitrate)))
    return {
        "container": container, "codec": codec, "lossless": bool(lossless),
        "bitrate": int(round(bitrate or 0)), "sample_rate": int(sample_rate or 0),
        "bit_depth": int(bit_depth or 0), "channels": int(channels or 0),
        "duration": float(duration or 0), "tier": tier, "tier_cn": QUALITY_TIER_NAMES[tier],
        "label": " ".join(p for p in parts if p),
    }


def _unknown_quality(container="", codec="", fmt_label=""):
    q = _quality_result(container, codec, False, 0, 0, 0, 0, 0, fmt_label or (codec or container or "未知").upper())
    return q


# ---------------------------------------------------------------- MP3
_MP3_BITRATES = {
    (1, 1): [0, 32, 64, 96, 128, 160, 192, 224, 256, 288, 320, 352, 384, 416, 448],
    (1, 2): [0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384],
    (1, 3): [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320],
    (2, 1): [0, 32, 48, 56, 64, 80, 96, 112, 128, 144, 160, 176, 192, 224, 256],
    (2, 2): [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160],
    (2, 3): [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160],
}
_MP3_SR = {3: [44100, 48000, 32000], 2: [22050, 24000, 16000], 0: [11025, 12000, 8000]}


def _mp3_header(data, pos):
    """解析 pos 处的 MPEG 音频帧头；无效返回 None。"""
    if pos + 4 > len(data):
        return None
    b1, b2, b3 = data[pos + 1], data[pos + 2], data[pos + 3]
    if data[pos] != 0xFF or (b1 & 0xE0) != 0xE0:
        return None
    vbits = (b1 >> 3) & 3
    lbits = (b1 >> 1) & 3
    if vbits == 1 or lbits == 0:
        return None
    group = 1 if vbits == 3 else 2
    layer = 4 - lbits  # 3->1, 2->2, 1->3
    br_idx = (b2 >> 4) & 0xF
    sr_idx = (b2 >> 2) & 3
    if br_idx in (0, 15) or sr_idx == 3:
        return None
    br = _MP3_BITRATES[(group, layer)][br_idx]
    sr = _MP3_SR[vbits][sr_idx]
    pad = (b2 >> 1) & 1
    ch_mode = (b3 >> 6) & 3
    spf = 384 if layer == 1 else (1152 if (layer == 2 or group == 1) else 576)
    if layer == 1:
        flen = (12 * br * 1000 // sr + pad) * 4
    elif layer == 2:
        flen = 144 * br * 1000 // sr + pad
    else:
        flen = (144 if group == 1 else 72) * br * 1000 // sr + pad
    return {"version": vbits, "group": group, "layer": layer, "bitrate": br, "sample_rate": sr,
            "channels": 1 if ch_mode == 3 else 2, "spf": spf, "frame_len": max(flen, 4), "mono": ch_mode == 3}


def _detect_mp3(data):
    off = 0
    if data[:3] == b"ID3" and len(data) >= 10:
        size = ((data[6] & 0x7F) << 21) | ((data[7] & 0x7F) << 14) | ((data[8] & 0x7F) << 7) | (data[9] & 0x7F)
        off = 10 + size + (10 if (data[5] & 0x10) else 0)
    hdr = None
    start = 0
    limit = min(len(data) - 4, off + 131072) if len(data) >= off else len(data) - 4
    pos = off
    while pos <= limit:
        h = _mp3_header(data, pos)
        if h:
            nxt = pos + h["frame_len"]
            if nxt + 4 <= len(data):
                h2 = _mp3_header(data, nxt)
                if h2 and h2["layer"] == h["layer"] and h2["sample_rate"] == h["sample_rate"]:
                    hdr, start = h, pos
                    break
            elif pos > len(data) - 2048:
                hdr, start = h, pos
                break
        pos += 1
    if hdr is None:
        return _unknown_quality("mp3", "mp3", "MP3")
    sr, br, spf = hdr["sample_rate"], hdr["bitrate"], hdr["spf"]
    duration = 0.0
    vbr_bytes = vbr_frames = 0
    side = (32 if not hdr["mono"] else 17) if hdr["group"] == 1 else (17 if not hdr["mono"] else 9)
    x = start + 4 + side
    tag = data[x:x + 4]
    if tag in (b"Xing", b"Info") and x + 8 <= len(data):
        flags = _u32be(data, x + 4)
        p = x + 8
        if flags & 1 and p + 4 <= len(data):
            vbr_frames = _u32be(data, p)
            p += 4
        if flags & 2 and p + 4 <= len(data):
            vbr_bytes = _u32be(data, p)
    elif data[start + 36:start + 40] == b"VBRI" and start + 54 <= len(data):
        vbr_bytes = _u32be(data, start + 46)
        vbr_frames = _u32be(data, start + 50)
    if vbr_frames and sr:
        duration = vbr_frames * spf / float(sr)
        bitrate = round((vbr_bytes or len(data)) * 8 / duration / 1000.0)
    else:
        bitrate = br
        if sr and br:
            duration = (len(data) - start) * 8 / (br * 1000.0)
    q = _quality_result("mp3", "mp3", False, bitrate, sr, 0, hdr["channels"], duration,
                        ("MP3" + (" VBR" if vbr_frames else "")))
    return q


# ---------------------------------------------------------------- FLAC
def _parse_flac_streaminfo(s):
    if len(s) < 34:
        return None
    bits = int.from_bytes(s[10:18], "big")
    sr = bits >> 44
    ch = ((bits >> 41) & 0x7) + 1
    bd = ((bits >> 36) & 0x1F) + 1
    total = bits & ((1 << 36) - 1)
    return {"sample_rate": sr, "channels": ch, "bit_depth": bd, "total_samples": total}


def _detect_flac(data):
    if data[:4] != b"fLaC":
        return _unknown_quality("flac", "flac", "FLAC")
    p = 4
    info = None
    while p + 4 <= len(data) and p < 4 + 65536:
        hdr_byte = data[p]
        blen = int.from_bytes(data[p + 1:p + 4], "big")
        body = p + 4
        if (hdr_byte & 0x7F) == 0:
            info = _parse_flac_streaminfo(data[body:body + blen])
            break
        p = body + blen
        if hdr_byte & 0x80:
            break
    if not info:
        return _unknown_quality("flac", "flac", "FLAC")
    dur = info["total_samples"] / float(info["sample_rate"]) if info["sample_rate"] and info["total_samples"] else 0
    br = round(len(data) * 8 / dur / 1000.0) if dur else 0
    return _quality_result("flac", "flac", True, br, info["sample_rate"], info["bit_depth"], info["channels"], dur, "FLAC")


# ---------------------------------------------------------------- WAV
def _detect_wav(data):
    p = 12
    tag = ch = sr = byte_rate = bits = 0
    data_size = 0
    while p + 8 <= len(data):
        cid = data[p:p + 4]
        csz = _u32le(data, p + 4)
        body = p + 8
        if cid == b"fmt " and body + 16 <= len(data):
            tag, ch, sr, byte_rate, _align, bits = struct.unpack("<HHIIHH", data[body:body + 16])
            if tag == 0xFFFE and csz >= 40 and body + 26 <= len(data):
                tag = struct.unpack("<H", data[body + 24:body + 26])[0]
        elif cid == b"data":
            data_size = csz if 0 < csz <= len(data) - body else (len(data) - body)
            break
        p = body + csz + (csz & 1)
    if not ch or not sr:
        return _unknown_quality("wav", "pcm", "WAV")
    if not byte_rate:
        byte_rate = sr * ch * bits // 8
    if not data_size:
        data_size = max(0, len(data) - 44)
    dur = data_size / float(byte_rate) if byte_rate else 0
    br = byte_rate * 8 / 1000.0
    lossless = tag in (1, 3)  # PCM / IEEE float
    codec = "pcm" if lossless else "wav_compressed"
    return _quality_result("wav", codec, lossless, br, sr, bits, ch, dur, "WAV" if lossless else "WAV(%d)" % tag)


# ---------------------------------------------------------------- AIFF
def _ext80(b):
    exp = ((b[0] & 0x7F) << 8) | b[1]
    mant = int.from_bytes(b[2:10], "big")
    if exp == 0 and mant == 0:
        return 0.0
    sign = -1 if (b[0] & 0x80) else 1
    return sign * mant * (2.0 ** (exp - 16383 - 63))


def _detect_aiff(data):
    p = 12
    ch = bits = 0
    sr = 0
    frames = 0
    while p + 8 <= len(data):
        cid = data[p:p + 4]
        csz = _u32be(data, p + 4)
        body = p + 8
        if cid == b"COMM" and body + 18 <= len(data):
            ch = struct.unpack(">h", data[body:body + 2])[0]
            frames = _u32be(data, body + 2)
            bits = struct.unpack(">h", data[body + 6:body + 8])[0]
            sr = int(_ext80(data[body + 8:body + 18]))
        p = body + csz + (csz & 1)
    if not sr or not ch:
        return _unknown_quality("aiff", "pcm", "AIFF")
    dur = frames / float(sr)
    br = sr * ch * bits / 1000.0
    return _quality_result("aiff", "pcm", True, br, sr, bits, ch, dur, "AIFF")


# ---------------------------------------------------------------- MP4 / M4A
def _iter_mp4_boxes(data, start, end):
    p = start
    while p + 8 <= end:
        size = _u32be(data, p)
        typ = data[p + 4:p + 8]
        hdr = 8
        if size == 1:
            if p + 16 > end:
                break
            size = int.from_bytes(data[p + 8:p + 16], "big")
            hdr = 16
        elif size == 0:
            size = end - p
        if size < hdr or p + size > end:
            break
        yield typ, p + hdr, p + size
        p += size


def _mp4_children(data, start, end, typ):
    return [(a, b) for t, a, b in _iter_mp4_boxes(data, start, end) if t == typ]


def _esds_walk(data, p, end, res, depth=0):
    while p + 2 <= end and depth < 8:
        tag = data[p]
        p += 1
        size = 0
        for _ in range(4):
            if p >= end:
                return
            b = data[p]
            p += 1
            size = (size << 7) | (b & 0x7F)
            if not (b & 0x80):
                break
        body = p
        body_end = min(end, p + size)
        if tag == 0x03:
            if body + 3 <= body_end:
                flags = data[body + 2]
                q = body + 3
                if flags & 0x80:
                    q += 2
                if flags & 0x40 and q < body_end:
                    q += 1 + data[q]
                if flags & 0x20:
                    q += 2
                _esds_walk(data, q, body_end, res, depth + 1)
        elif tag == 0x04:
            if body + 13 <= body_end:
                res["oti"] = data[body]
                res["max_br"] = _u32be(data, body + 5)
                res["avg_br"] = _u32be(data, body + 9)
                _esds_walk(data, body + 13, body_end, res, depth + 1)
        elif tag == 0x05:
            res["asc"] = bytes(data[body:body_end])
        p = body_end


def _parse_audio_sample_entry(data, e0, e1, etyp):
    info = {"etype": etyp, "channels": 0, "sample_size": 0, "sample_rate": 0}
    if e0 + 28 > e1:
        return info
    ver = struct.unpack(">H", data[e0 + 8:e0 + 10])[0]
    info["channels"] = struct.unpack(">H", data[e0 + 16:e0 + 18])[0]
    info["sample_size"] = struct.unpack(">H", data[e0 + 18:e0 + 20])[0]
    info["sample_rate"] = _u32be(data, e0 + 24) >> 16
    child_start = e0 + 28
    if ver == 1:
        child_start = e0 + 44
    elif ver == 2:
        child_start = e0 + 28  # 少见，按 v0 处理
    if child_start >= e1:
        return info
    boxes = list(_iter_mp4_boxes(data, child_start, e1))
    expanded = []
    for t, a, b in boxes:
        if t == b"wave":
            expanded.extend(_iter_mp4_boxes(data, a, b))
        else:
            expanded.append((t, a, b))
    for t, a, b in expanded:
        if t == b"esds":
            res = {}
            try:
                _esds_walk(data, a + 4, b, res)
            except Exception:
                pass
            info["esds"] = res
        elif t == b"alac" and a + 28 <= b:
            info["alac"] = {
                "bit_depth": data[a + 9], "channels": data[a + 13],
                "avg_br": _u32be(data, a + 20), "sample_rate": _u32be(data, a + 24),
            }
        elif t == b"dfLa" and a + 4 + 34 <= b:
            info["flac"] = _parse_flac_streaminfo(data[a + 4:a + 4 + 34])
    return info


def _detect_mp4(data):
    moov = _mp4_children(data, 0, len(data), b"moov")
    if not moov:
        return _unknown_quality("m4a", "unknown", "M4A")
    m0, m1 = moov[0]
    tracks = []
    for ta, tb in _mp4_children(data, m0, m1, b"trak"):
        mdia = _mp4_children(data, ta, tb, b"mdia")
        if not mdia:
            continue
        da, db = mdia[0]
        handler = b""
        for t, a, b in _iter_mp4_boxes(data, da, db):
            if t == b"hdlr" and a + 12 <= b:
                handler = data[a + 8:a + 12]
        if handler != b"soun":
            continue
        timescale = duration = 0
        for t, a, b in _iter_mp4_boxes(data, da, db):
            if t == b"mdhd" and a + 20 <= b:
                v = data[a]
                if v == 1 and a + 32 <= b:
                    timescale = _u32be(data, a + 20)
                    duration = int.from_bytes(data[a + 24:a + 32], "big") & 0xFFFFFFFFFFFF
                else:
                    timescale = _u32be(data, a + 12)
                    duration = _u32be(data, a + 16)
        entry = None
        for t, a, b in _iter_mp4_boxes(data, da, db):
            if t == b"minf":
                for t2, a2, b2 in _iter_mp4_boxes(data, a, b):
                    if t2 == b"stbl":
                        for t3, a3, b3 in _iter_mp4_boxes(data, a2, b2):
                            if t3 == b"stsd" and a3 + 16 <= b3:
                                esize = _u32be(data, a3 + 8)
                                etyp = data[a3 + 12:a3 + 16]
                                e0 = a3 + 16
                                e1 = min(b3, a3 + 8 + esize) if esize >= 8 else b3
                                entry = _parse_audio_sample_entry(data, e0, e1, etyp)
        tracks.append({"timescale": timescale, "duration": duration, "entry": entry})
    tr = tracks[0] if tracks else None
    dur = 0.0
    if tr and tr["timescale"]:
        dur = tr["duration"] / float(tr["timescale"])
    if not tr or not tr["entry"]:
        br = round(len(data) * 8 / dur / 1000.0) if dur else 0
        return _quality_result("m4a", "unknown", False, br, 0, 0, 0, dur, "M4A")
    e = tr["entry"]
    etype = e["etype"]
    if etype == b"alac" or "alac" in e:
        al = e.get("alac") or {}
        sr = al.get("sample_rate") or e["sample_rate"]
        ch = al.get("channels") or e["channels"]
        bd = al.get("bit_depth") or e["sample_size"] or 16
        br = (al.get("avg_br") or 0) / 1000.0
        if not br and dur:
            br = len(data) * 8 / dur / 1000.0
        return _quality_result("m4a", "alac", True, br, sr, bd, ch, dur, "M4A/ALAC")
    if "flac" in e:
        fl = e["flac"]
        sr = fl["sample_rate"]
        br = round(len(data) * 8 / dur / 1000.0) if dur else 0
        return _quality_result("m4a", "flac", True, br, sr, fl["bit_depth"], fl["channels"], dur, "M4A/FLAC")
    es = e.get("esds") or {}
    oti = es.get("oti", 0)
    avg_br = (es.get("avg_br") or 0) / 1000.0
    max_br = (es.get("max_br") or 0) / 1000.0
    if not avg_br and dur:
        avg_br = len(data) * 8 / dur / 1000.0
    br = avg_br or max_br
    sr = e["sample_rate"] or 0
    ch = e["channels"] or 0
    lossless = False
    codec = "aac"
    flabel = "M4A/AAC"
    if oti in (0x69, 0x6B):
        codec, flabel = "mp3", "M4A/MP3"
    elif oti == 0x40 or oti == 0:
        aot = 0
        asc = es.get("asc") or b""
        if asc:
            aot = asc[0] >> 3
            if aot == 31 and len(asc) >= 2:
                aot = 32 + (((asc[0] & 7) << 3) | (asc[1] >> 5))
        if aot == 5:
            flabel = "M4A/HE-AAC"
        elif aot == 29:
            flabel = "M4A/HE-AACv2"
        elif aot == 2:
            flabel = "M4A/AAC"
    elif oti == 0xA5:
        codec, flabel = "ac3", "M4A/AC3"
    elif oti == 0xDD:
        codec, flabel = "vorbis", "M4A/Vorbis"
    return _quality_result("m4a", codec, lossless, br, sr, 0, ch, dur, flabel)


# ---------------------------------------------------------------- OGG / OPUS
def _detect_ogg(data):
    pkt = b""
    try:
        if data[:4] == b"OggS" and len(data) >= 28:
            nseg = data[26]
            pkt_off = 27 + nseg
            pkt = data[pkt_off:pkt_off + 64]
    except Exception:
        pkt = b""
    codec = "unknown"
    container = "ogg"
    fmlabel = "OGG"
    ch = 0
    sr = 0
    nominal = 0
    if pkt.startswith(b"\x01vorbis") and len(pkt) >= 30:
        codec = "vorbis"
        ch = pkt[11]
        sr = _u32le(pkt, 12)
        nominal = abs(struct.unpack("<i", pkt[20:24])[0]) / 1000.0
    elif pkt.startswith(b"OpusHead") and len(pkt) >= 19:
        codec = "opus"
        container = "opus"
        fmlabel = "OPUS"
        ch = pkt[9]
        sr = 48000
        nominal = 0
    # 时长：最后一个 OggS 页的 granule 位置
    dur = 0.0
    tail = data[-65536:] if len(data) > 65536 else data
    idx = tail.rfind(b"OggS")
    if idx >= 0 and idx + 14 <= len(tail):
        gran = int.from_bytes(tail[idx + 6:idx + 14], "little", signed=False)
        if gran and gran < (1 << 62) and sr:
            dur = gran / float(sr)
    br = round(len(data) * 8 / dur / 1000.0) if dur else nominal
    if codec == "unknown":
        return _unknown_quality("ogg", "unknown", "OGG")
    if codec == "opus":
        return _quality_result("opus", "opus", False, br, sr, 0, ch, dur, "OPUS")
    return _quality_result("ogg", "vorbis", False, br, sr, 0, ch, dur, "OGG Vorbis")


# ---------------------------------------------------------------- AAC（ADTS 裸流）
_ADTS_SR = [96000, 88200, 64000, 48000, 44100, 32000, 24000, 22050, 16000, 12000, 11025, 8000, 7350]


def _detect_adts(data):
    p = 0
    if data[:3] == b"ID3" and len(data) >= 10:
        size = ((data[6] & 0x7F) << 21) | ((data[7] & 0x7F) << 14) | ((data[8] & 0x7F) << 7) | (data[9] & 0x7F)
        p = 10 + size
    frames = 0
    total_bytes = 0
    sr = 0
    ch = 0
    first_br = 0
    while p + 7 <= len(data):
        if data[p] != 0xFF or (data[p + 1] & 0xF6) != 0xF0:
            break
        b2, b3, b4, b5, b6 = data[p + 2], data[p + 3], data[p + 4], data[p + 5], data[p + 6]
        sr_idx = (b2 >> 2) & 0xF
        if sr_idx >= len(_ADTS_SR):
            break
        sr = _ADTS_SR[sr_idx]
        ch = ((b2 & 1) << 2) | ((b3 >> 6) & 3)
        flen = ((b3 & 3) << 11) | (b4 << 3) | ((b5 >> 5) & 7)
        if flen < 7 or p + flen > len(data):
            break
        if not first_br:
            first_br = flen * 8 * sr / 1024.0 / 1000.0
        frames += 1
        total_bytes += flen
        p += flen
    if not frames or not sr:
        return _unknown_quality("aac", "aac", "AAC")
    dur = frames * 1024.0 / sr
    br = total_bytes * 8 / dur / 1000.0
    return _quality_result("aac", "aac", False, br, sr, 0, ch, dur, "AAC")


# ---------------------------------------------------------------- WMA
def _detect_wma(data):
    guid = b"\xa1\xdc\xab\x8c\x47\xa9\xcf\x11\x8e\xe4\x00\xc0\x0c\x20\x53\x65"
    p = data.find(guid, 0, 65536)
    sr = 0
    br = 0
    dur = 0.0
    if p >= 0 and p + 24 + 80 <= len(data):
        payload = p + 24
        play_dur = int.from_bytes(data[payload + 40:payload + 48], "little")
        preroll = int.from_bytes(data[payload + 56:payload + 64], "little")
        max_br = _u32le(data, payload + 76)
        br = max_br / 1000.0
        if play_dur:
            dur = max(0.0, play_dur / 1e7 - preroll / 1000.0)
    return _quality_result("wma", "wma", False, br, sr, 0, 0, dur, "WMA")


# ---------------------------------------------------------------- 入口
def detect_audio_quality(data, filename=""):
    """识别一段标准音频数据的品质（纯标准库解析文件头）。返回 dict，见 _quality_result。"""
    if not data or len(data) < 16:
        return _unknown_quality()
    try:
        if data[:4] == b"fLaC":
            return _detect_flac(data)
        if data[:4] == b"RIFF" and data[8:12] == b"WAVE":
            return _detect_wav(data)
        if data[:4] == b"FORM" and data[8:12] in (b"AIFF", b"AIFC"):
            return _detect_aiff(data)
        if data[:4] == b"OggS":
            return _detect_ogg(data)
        if data[4:8] == b"ftyp":
            return _detect_mp4(data)
        if data[:4] == b"MAC ":
            return _quality_result("ape", "ape", True, 0, 0, 0, 0, 0, "APE")
        if data[:4] == b"wvpk":
            return _quality_result("wv", "wavpack", True, 0, 0, 0, 0, 0, "WavPack")
        if data[:4] == b"TTA1":
            return _quality_result("tta", "tta", True, 0, 0, 0, 0, 0, "TTA")
        if data[:4] == b"DSD ":
            return _quality_result("dsf", "dsd", True, 0, 0, 0, 0, 0, "DSF(DSD)")
        if data[:4] == b"FRM8":
            return _quality_result("dff", "dsd", True, 0, 0, 0, 0, 0, "DFF(DSD)")
        if data[:16] == b"\x30\x26\xB2\x75\x8E\x66\xCF\x11\xA6\xD9\x00\xAA\x00\x62\xCE\x6C":
            return _detect_wma(data)
        if data[:3] == b"ID3":
            # ID3 开头可能是 MP3 也可能是 ADTS AAC（极少见）；看后面的帧同步
            off = 10 + (((data[6] & 0x7F) << 21) | ((data[7] & 0x7F) << 14) | ((data[8] & 0x7F) << 7) | (data[9] & 0x7F)) if len(data) >= 10 else 0
            if off + 2 <= len(data) and data[off] == 0xFF and (data[off + 1] & 0xF6) == 0xF0 and (data[off + 1] & 0x01) == 0:
                return _detect_adts(data)
            return _detect_mp3(data)
        if data[0] == 0xFF and data[1] in (0xF1, 0xF9):
            return _detect_adts(data)
        if data[0] == 0xFF and (data[1] & 0xE0) == 0xE0:
            return _detect_mp3(data)
    except Exception:
        pass
    return _unknown_quality()


def detect_audio_file(path):
    try:
        with open(path, "rb") as f:
            data = f.read()
    except OSError:
        return _unknown_quality()
    return detect_audio_quality(data)


# ---------------------------------------------------------------- 目标解析
def resolve_target(src, out_format="original", quality="auto"):
    """根据源品质与所选输出格式/品质，计算目标方案。

    返回 dict: format, tier, bitrate, convert(bool), lossless(bool)
    """
    src_fmt = (src or {}).get("container") or ""
    if src_fmt not in AUDIO_FORMATS:
        src_fmt = ""
    src_tier = (src or {}).get("tier") or "unknown"
    if src_tier not in QUALITY_TIER_RANK:
        src_tier = "unknown"
    src_lossless = bool((src or {}).get("lossless"))
    if out_format not in ("original",) + AUDIO_FORMATS:
        out_format = "original"
    if quality not in ("auto", "normal", "high", "excellent", "lossless"):
        quality = "auto"

    if out_format == "original" and quality == "auto":
        return {"format": src_fmt or "original", "tier": src_tier, "bitrate": int((src or {}).get("bitrate") or 0),
                "convert": False, "lossless": src_lossless}

    if out_format == "original":
        if quality == "lossless":
            fmt = (src_fmt or "flac") if src_lossless else "flac"
        else:
            if src_fmt in ("mp3", "m4a", "aac", "ogg", "opus") and not src_lossless:
                fmt = src_fmt
            else:
                fmt = "mp3"
    else:
        fmt = out_format

    if fmt in ("wav", "flac"):
        convert = not (src_lossless and src_fmt == fmt)
        return {"format": fmt, "tier": "lossless", "bitrate": 0, "convert": convert, "lossless": True}

    if quality == "auto":
        tier = src_tier if src_tier in ("normal", "high", "excellent") else "excellent"
    elif quality == "lossless":
        tier = "excellent"  # 有损格式最高只到“优品”（最高码率）
    else:
        tier = quality
    bitrate = LOSSY_BITRATES[fmt][tier]
    convert = not (src_fmt == fmt and src_tier == tier and not src_lossless)
    return {"format": fmt, "tier": tier, "bitrate": bitrate, "convert": convert, "lossless": False}


def plan_target_label(plan):
    """把目标方案格式化成中文短标签，如 “优品 MP3 320kbps”“无损 FLAC”。"""
    fmt = plan.get("format", "")
    fmt_up = fmt.upper() if fmt and fmt != "original" else ""
    if plan.get("lossless") or plan.get("tier") == "lossless":
        return ("无损 " + fmt_up).strip()
    tier_cn = QUALITY_TIER_NAMES.get(plan.get("tier"), "")
    br = plan.get("bitrate") or 0
    if plan.get("convert"):
        return ("%s %s %dkbps" % (tier_cn, fmt_up, br)).strip()
    return ("%s %s" % (tier_cn, fmt_up)).strip()


def is_quality_upgrade(src, plan):
    """源品质低于目标品质（低音质转高音质）→ True。源品质未知时不算。"""
    src_rank = QUALITY_TIER_RANK.get((src or {}).get("tier") or "unknown", 0)
    if src_rank == 0:
        return False
    return bool(plan.get("convert")) and QUALITY_TIER_RANK.get(plan.get("tier") or "unknown", 0) > src_rank


def quality_upgrade_warning(items):
    """生成“低音质转高音质”提醒文本。items: [(显示文件名, 源品质dict, 目标plan)]"""
    lines = ["低音质转成高品音质格式，音质不会提升，且文件占用会加大。", ""]
    tiers = []
    for _name, _src, plan in items:
        if plan.get("tier") not in tiers:
            tiers.append(plan.get("tier"))
    tiers.sort(key=lambda t: QUALITY_TIER_RANK.get(t, 0), reverse=True)
    if len(tiers) == 1 and tiers[0] != "lossless":
        t = plan_target_label(items[0][2])
        lines.append("目标输出：%s" % t)
    else:
        lines.append("目标输出：" + " / ".join(plan_target_label(p) for _n, _s, p in items[:1]))
    lines.append("")
    lines.append("以下 %d 个音乐文件原品质低于目标品质：" % len(items))
    for i, (name, src, plan) in enumerate(items, 1):
        lines.append("  %d. %s" % (i, name))
        lines.append("       原品质：%s  →  转为：%s" % (src.get("label") or "未知", plan_target_label(plan)))
    lines.append("")
    lines.append("是否仍要继续？")
    return "\n".join(lines)


# ---------------------------------------------------------------- ffmpeg 转码
_FFMPEG_STATE = {"searched": False, "path": None}


def find_ffmpeg():
    """查找可用的 ffmpeg：环境变量 FFMPEG_BINARY / PATH / 脚本同目录 / imageio-ffmpeg。"""
    if _FFMPEG_STATE["searched"]:
        return _FFMPEG_STATE["path"]
    _FFMPEG_STATE["searched"] = True
    cands = []
    env = os.environ.get("FFMPEG_BINARY") or os.environ.get("FFMPEG_PATH")
    if env:
        cands.append(env)
    w = shutil.which("ffmpeg")
    if w:
        cands.append(w)
    try:
        here = os.path.dirname(os.path.abspath(__file__))
    except NameError:
        here = os.getcwd()
    for name in ("ffmpeg.exe", "ffmpeg", os.path.join("ffmpeg", "bin", "ffmpeg.exe"), os.path.join("bin", "ffmpeg.exe"), os.path.join("bin", "ffmpeg")):
        cands.append(os.path.join(here, name))
    try:
        import imageio_ffmpeg  # 可选：pip install imageio-ffmpeg 自带 ffmpeg 二进制
        cands.append(imageio_ffmpeg.get_ffmpeg_exe())
    except Exception:
        pass
    for c in cands:
        if not c:
            continue
        path = c if os.path.isfile(c) else shutil.which(c)
        if path and os.path.isfile(path):
            try:
                r = subprocess.run([path, "-hide_banner", "-version"], stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=8)
                if r.returncode == 0:
                    _FFMPEG_STATE["path"] = path
                    return path
            except Exception:
                continue
    _FFMPEG_STATE["path"] = None
    return None


def _ffmpeg_encode_args(fmt, plan, src_info):
    if fmt == "mp3":
        return ["-c:a", "libmp3lame", "-b:a", "%dk" % plan["bitrate"]]
    if fmt == "m4a":
        return ["-c:a", "aac", "-b:a", "%dk" % plan["bitrate"], "-movflags", "+faststart"]
    if fmt == "aac":
        return ["-c:a", "aac", "-b:a", "%dk" % plan["bitrate"], "-f", "adts"]
    if fmt == "ogg":
        return ["-c:a", "libvorbis", "-b:a", "%dk" % plan["bitrate"]]
    if fmt == "opus":
        return ["-c:a", "libopus", "-b:a", "%dk" % plan["bitrate"]]
    if fmt == "flac":
        return ["-c:a", "flac", "-compression_level", "5"]
    if fmt == "wav":
        bd = (src_info or {}).get("bit_depth") or 0
        sr = (src_info or {}).get("sample_rate") or 0
        codec = "pcm_s24le" if (bd >= 24 or sr > 48000) else "pcm_s16le"
        return ["-c:a", codec]
    raise DecryptError("不支持的目标格式：%s" % fmt)


def convert_audio_bytes(audio, src_ext, plan, src_info=None):
    """把标准音频字节转码为 plan 指定的目标格式/品质，返回转换后的字节。需要 ffmpeg。"""
    ff = find_ffmpeg()
    if not ff:
        raise DecryptError("需要转码/转换格式，但没有找到 ffmpeg：请安装 ffmpeg 并加入 PATH，"
                           "或把 ffmpeg.exe 放到本工具同目录（也可 pip install imageio-ffmpeg 自动带一个）")
    fmt = plan["format"]
    src_ext = (src_ext or (src_info or {}).get("container") or "bin").lower().lstrip(".")
    if src_ext in ("", "original", "bin", "cache"):
        src_ext = (src_info or {}).get("container") or "bin"
    with tempfile.TemporaryDirectory(prefix="music_unlock_") as td:
        in_path = os.path.join(td, "in." + src_ext)
        out_path = os.path.join(td, "out." + fmt)
        with open(in_path, "wb") as f:
            f.write(audio)
        cmd = [ff, "-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-i", in_path,
               "-vn", "-map", "0:a:0"] + _ffmpeg_encode_args(fmt, plan, src_info) + [out_path]
        try:
            p = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=600)
        except Exception as e:
            raise DecryptError("调用 ffmpeg 转码失败：%s" % e)
        if p.returncode != 0 or not os.path.isfile(out_path) or os.path.getsize(out_path) == 0:
            err = (p.stderr or b"").decode("utf-8", "replace").strip().splitlines()
            raise DecryptError("ffmpeg 转码失败：%s" % (err[-1] if err else "未知错误（返回码 %d）" % p.returncode))
        with open(out_path, "rb") as f:
            return f.read()


# ============================================================================
# 命令行界面
# ============================================================================

_KNOWN_EXTS = {
    "ncm", "uc", "kwm", "xm", "mg3d", "cache", "mdl",
    "kgm", "kgma", "vpr", "kgg", "ofl_en",
    "tm0", "tm2", "tm3", "tm6",
} | _QMC_EXTS | {"qmc%d" % i for i in range(10)}

_TAG_HINT_SHOWN = [False]


def _ext_of(name):
    return os.path.splitext(name)[1][1:].lower()


def _sanitize_filename(name):
    name = re.sub(r'[\\/:*?"<>|\x00-\x1f]+', "_", name).strip(" .")
    return name[:120] or "output"


def _collect_files(paths, recursive, extra_exts=()):
    wanted = _KNOWN_EXTS | set(extra_exts)
    files = []
    missing = []
    for p in paths:
        if os.path.isdir(p):
            if recursive:
                for root, dirs, names in os.walk(p):
                    dirs[:] = sorted(d for d in dirs if not d.startswith("."))
                    for name in sorted(names):
                        if not name.startswith(".") and _ext_of(name) in wanted:
                            files.append(os.path.join(root, name))
            else:
                for name in sorted(os.listdir(p)):
                    fp = os.path.join(p, name)
                    if os.path.isfile(fp) and not name.startswith(".") and _ext_of(name) in wanted:
                        files.append(fp)
        elif os.path.isfile(p):
            files.append(p)
        else:
            missing.append(p)
    seen = set()
    uniq = []
    for f in files:
        key = os.path.abspath(f)
        if key not in seen:
            seen.add(key)
            uniq.append(f)
    return uniq, missing


def _decrypt_or_plain(data, ext_in, soda_key):
    """解密；若本来就是标准音频则原样返回。返回 (audio, out_ext, info, desc, encrypted)。"""
    try:
        audio, out_ext, info, desc = decrypt_data(data, ext_in, soda_key)
        return audio, out_ext, info, desc, True
    except NotEncrypted as e:
        return data, str(e), None, "标准音频", False


def _conversion_requested(args):
    return getattr(args, "format", "original") != "original" or getattr(args, "quality", "auto") != "auto"


def _apply_conversion(audio, out_ext, desc, encrypted, args, src_q=None):
    """按 args.format / args.quality 转码或透传，返回 (audio, out_ext, desc)。"""
    if not _conversion_requested(args):
        return audio, out_ext, desc
    if src_q is None:
        src_q = detect_audio_quality(audio)
    plan = resolve_target(src_q, args.format, args.quality)
    if plan["convert"]:
        converted = convert_audio_bytes(audio, out_ext, plan, src_q)
        verb = "解密并转为" if encrypted else "转为"
        return converted, plan["format"], "%s %s（源：%s）" % (verb, plan_target_label(plan), src_q["label"])
    return audio, out_ext, "%s（已是目标品质 %s，未转码）" % (desc, plan_target_label(plan))


def _scan_quality_upgrades(files, soda_key, out_format, quality):
    """扫描哪些文件属于“低音质转成更高品质”，返回 [(文件名, 源品质dict, 目标plan)]。"""
    upgrades = []
    if out_format == "original" and quality == "auto":
        return upgrades
    for src in files:
        try:
            with open(src, "rb") as f:
                data = f.read()
            audio, _ext, _info, _desc, _enc = _decrypt_or_plain(data, _ext_of(src), soda_key)
            q = detect_audio_quality(audio)
            plan = resolve_target(q, out_format, quality)
            if is_quality_upgrade(q, plan):
                upgrades.append((os.path.basename(src), q, plan))
        except Exception:
            continue
    return upgrades


def _process_file(src, args, soda_key=None):
    t0 = time.time()
    with open(src, "rb") as f:
        data = f.read()
    stem, ext_in = os.path.splitext(os.path.basename(src))
    ext_hint = ext_in[1:].lower()
    audio, out_ext, info, desc, encrypted = _decrypt_or_plain(data, ext_hint, soda_key)
    if not encrypted and not _conversion_requested(args):
        raise NotEncrypted(out_ext)
    audio, out_ext, desc = _apply_conversion(audio, out_ext, desc, encrypted, args)

    if args.rename and info and info.get("title"):
        name = info["title"]
        if info.get("artists"):
            name += " - " + ", ".join(info["artists"])
        stem = _sanitize_filename(name)

    base_dir = args.output if args.output else os.path.dirname(os.path.abspath(src))
    out_path = os.path.join(base_dir, stem + "." + out_ext)
    if os.path.abspath(out_path) == os.path.abspath(src):
        raise DecryptError("输出路径与源文件相同，已取消")

    if os.path.exists(out_path) and not args.overwrite:
        return "skip", out_path, len(audio), desc, time.time() - t0, False

    tmp_path = out_path + ".part"
    try:
        with open(tmp_path, "wb") as f:
            f.write(audio)
        os.replace(tmp_path, out_path)
    finally:
        if os.path.exists(tmp_path):
            try:
                os.remove(tmp_path)
            except OSError:
                pass

    tagged = False
    if args.tag and info and (info.get("title") or info.get("artists") or info.get("album") or info.get("cover")):
        if _mutagen_available():
            tagged = _write_tags(out_path, out_ext, info)
        elif not _TAG_HINT_SHOWN[0]:
            _TAG_HINT_SHOWN[0] = True
            print("提示：未安装 mutagen，已跳过写入歌曲标签/封面（pip install mutagen 可启用，或加 --no-tag 关闭提示）")
    return "ok", out_path, len(audio), desc, time.time() - t0, tagged


def _print_formats():
    print("""music_unlock.py %s —— 支持的加密格式：

  网易云音乐   .ncm（完整支持：歌名/歌手/专辑/封面可写入标签）
               .uc（缓存文件）
  QQ 音乐      QMCv1 静态：.qmc0 .qmc2 .qmc3 .qmcflac .qmcogg .qmcra .tkm
                           .bkcmp3 .bkcflac .bkcm4a .bkcwav .bkcape .bkcogg .bkcwma 等
               QMCv2：.mflac .mflac0 .mflach .mgg .mgg0 .mgg1 .mggl .mmp4
                      .qmc4 .qmc6 .qmc8 .qmcflac .qmcogg（Map / RC4 / QTag / EncV2）
               TM：.tm0 .tm2 .tm3 .tm6；缓存：.cache
  酷狗音乐     .kgm .kgma（KGM v3）、.vpr
               （注：新式 .kgg 需要酷狗客户端密钥库，暂不支持）
  酷我音乐     .kwm
  虾米音乐     .xm
  咪咕音乐     .mg3d
  汽水音乐     CENC（AES-CTR）加密的 MP4/M4A 音频（电脑版缓存等）
               · 已有加密文件：配合 --playauth <PlayAuth字符串> 或 --soda-key <32位hex> 解密
               · 在线取歌（无需登录）：--soda-search 歌名 / --soda-get 分享链接或ID
                 免费曲目直接得完整 m4a；会员曲目公开接口只提供试听片段
               · 电脑版缓存一键解密：--soda-cache [LunaCacheV2目录]
                 自动读取 entries.db 里的 PlayAuth（spade）并解密同目录 .bin
               （注：Android 版 .mdl 私有缓存格式暂不支持）

输出格式与品质（自动识别源文件品质；转码需要 ffmpeg）：
  --format   original（保持原格式，默认）/ mp3 / wav / flac / m4a / aac / ogg / opus
  --quality  auto（保持源品质，默认）/ normal 普通 / high 高品 / excellent 优品 / lossless 无损
             普通 ≈128kbps · 高品 ≈192kbps · 优品 ≈320kbps · 无损 = FLAC / WAV
  --info     只识别并显示文件的品质（如：优品 · MP3 320kbps 44kHz）
  源品质低于所选目标品质时会提示“低音质转成高品音质格式，音质不会提升，且文件占用会加大”并列出文件

暂不支持：QQ 音乐 STag 新加密（无内嵌密钥）、JOOX .ofl_en（需要 UUID）、酷狗 .kgg、汽水音乐 .mdl。""" % VERSION)


def _fmt_secs(sec):
    try:
        sec = int(round(float(sec)))
    except Exception:
        return "?"
    return "%d:%02d" % (sec // 60, sec % 60)


def _soda_cli(args):
    """处理 --soda-search / --soda-parse / --soda-get / --soda-cache；未使用这些选项时返回 None。"""
    if args.soda_search is None and args.soda_parse is None and args.soda_get is None and args.soda_cache is None:
        return None
    out_dir = args.output

    if args.soda_search is not None:
        kw = args.soda_search.strip()
        if not kw:
            print("--soda-search 需要关键词，例如：--soda-search 晴天", file=sys.stderr)
            return 2
        try:
            hits = soda_search(kw)
        except SodaError as e:
            print("搜索失败：%s" % e, file=sys.stderr)
            return 1
        if not hits:
            print("没有搜到相关曲目。")
            return 1
        print("汽水音乐搜索“%s”，共 %d 条候选：" % (kw, len(hits)))
        for i, h in enumerate(hits, 1):
            flag = "会员" if h["vip"] else ("试听" if h["preview"] else "免费")
            extra = []
            if h.get("artist"):
                extra.append(h["artist"])
            if h.get("duration"):
                extra.append(_fmt_secs(h["duration"]))
            print("%2d. [%s] %s%s  ID=%s" % (
                i, flag, h["title"],
                ("  —  " + "  ".join(extra)) if extra else "", h["id"]))
        print("\n下载示例：python music_unlock.py --soda-get %s -o 下载目录" % hits[0]["id"])
        return 0

    if args.soda_parse is not None:
        try:
            info = soda_resolve_track(args.soda_parse)
        except SodaError as e:
            print("解析失败：%s" % e, file=sys.stderr)
            return 1
        print("曲目：%s%s" % (info["name"], ("  -  " + info["artist"]) if info["artist"] else ""))
        if info.get("album"):
            print("专辑：%s" % info["album"])
        print("时长：%s" % _fmt_secs(info["duration"]))
        print("曲目 ID：%s" % info["track_id"])
        if info["vip"]:
            print("属性：会员曲目" + ("；公开接口只提供 %s 试听" % _fmt_secs(info["preview_duration"]) if info["preview"] else ""))
        elif info["preview"]:
            print("属性：公开接口只提供 %s 试听" % _fmt_secs(info["preview_duration"]))
        else:
            print("属性：公开接口可获取完整音频")
        print("可用音质：")
        seen = set()
        for s_ in sorted(info["streams"], key=lambda x: (_SODA_QUALITY_RANK.get(x["quality"], 0), x["bitrate"]), reverse=True):
            key = (s_["quality"], s_["bitrate"])
            if key in seen:
                continue
            seen.add(key)
            print("  %-8s %-4s %5d kbps  %6s  %s" % (
                s_["quality"] or "?", s_["format"], int(s_["bitrate"] / 1000),
                _fmt_secs(s_["duration"]), _fmt_size(s_["size"]) if s_["size"] else ""))
        if info["vip"] or info["preview"]:
            print("\n提示：会员曲目整曲需登录 Cookie + 官方客户端签名（go-music-dl 的做法），公开接口拿不到 PlayAuth；")
            print("      若你用汽水音乐电脑版播放过，可直接 --soda-cache 自动解密本地缓存里的整曲。")
        return 0

    if args.soda_get is not None:
        if out_dir:
            try:
                os.makedirs(out_dir, exist_ok=True)
            except OSError as e:
                print("无法创建输出目录 %s：%s" % (out_dir, e), file=sys.stderr)
                return 2
        else:
            out_dir = "."
        t0 = time.time()
        try:
            res = soda_get_track(args.soda_get, out_dir, quality=args.soda_quality,
                                 overwrite=args.overwrite, tag=args.tag)
        except SodaError as e:
            print("下载失败：%s" % e, file=sys.stderr)
            return 1
        info = res["info"]
        if not args.quiet:
            extra = "，已写入标签" if res["tagged"] else ""
            print("成功  %s -> %s  （%s，%s，%.2fs%s）" % (
                info["name"] + ((" - " + info["artist"]) if info["artist"] else ""),
                res["out_path"], res["desc"], _fmt_size(res["size"]), time.time() - t0, extra))
            if info["preview"]:
                print("提示：这是会员曲目，公开接口只提供 %s 的试听片段；整曲请用汽水音乐电脑版缓存（--soda-cache）自动解密。" % _fmt_secs(info["preview_duration"]))
        return 0

    if args.soda_cache is not None:
        cache = soda_default_cache_dir() if args.soda_cache == "__auto__" else os.path.expanduser(args.soda_cache)
        if args.soda_cache == "__auto__":
            print("未指定目录，自动探测汽水音乐电脑版缓存：%s" % (cache or "(未找到)"))
        try:
            def on_ev(ev):
                if args.quiet:
                    return
                tag = {"ok": "成功", "skip": "跳过", "fail": "失败"}.get(ev["status"], ev["status"])
                if ev["status"] == "ok":
                    print("[%d/%d] %s  %s -> %s  （%s，%s）" % (
                        ev["index"], ev["total"], tag, ev["name"], ev["out"], ev["desc"], _fmt_size(ev["size"])))
                elif ev["status"] == "skip":
                    print("[%d/%d] %s  %s：%s" % (ev["index"], ev["total"], tag, ev["name"], ev["msg"]))
                else:
                    print("[%d/%d] %s  %s：%s" % (ev["index"], ev["total"], tag, ev["name"], ev["msg"]), file=sys.stderr)
            t0 = time.time()
            summary = soda_decrypt_cache(cache, out_dir, overwrite=args.overwrite, on_event=on_ev)
        except SodaError as e:
            print("失败：%s" % e, file=sys.stderr)
            return 1
        print("完成：共 %d 条缓存，成功 %d，跳过 %d，失败 %d，用时 %.2fs" % (
            summary["total"], summary["ok"], summary["skip"], summary["fail"], time.time() - t0))
        print("输出目录：%s" % summary["out_dir"])
        return 0 if summary["fail"] == 0 else 1
    return None


def _cmd_info(args, soda_key=None):
    """--info：只识别并显示文件品质。"""
    fail = 0
    for p in args.info:
        if not os.path.isfile(p):
            print("失败：文件不存在 -> %s" % p, file=sys.stderr)
            fail += 1
            continue
        try:
            with open(p, "rb") as f:
                data = f.read()
            audio, _ext, _info, _desc, encrypted = _decrypt_or_plain(data, _ext_of(p), soda_key)
        except DecryptError as e:
            print("%s  未知（%s）" % (os.path.basename(p), e))
            fail += 1
            continue
        q = detect_audio_quality(audio)
        line = "%s  %s" % (os.path.basename(p), q["label"])
        if encrypted:
            line += "（加密文件，解密后识别）"
        if _conversion_requested(args):
            plan = resolve_target(q, args.format, args.quality)
            line += "  →  目标：%s（%s）" % (plan_target_label(plan), "需转码" if plan["convert"] else "无需转码")
            if is_quality_upgrade(q, plan):
                line += "  [低音质转高音质：音质不会提升，文件会变大]"
        print(line)
    return 0 if fail == 0 else 1


def main(argv=None):
    parser = argparse.ArgumentParser(
        prog="music_unlock.py",
        description="解密网易云音乐 / QQ音乐 / 酷狗 / 酷我 / 虾米 / 咪咕 / 汽水音乐 的加密音频文件（单文件、零依赖）",
        epilog="示例：python3 music_unlock.py -o out -r ~/Music/下载",
        formatter_class=argparse.RawDescriptionHelpFormatter,
    )
    parser.add_argument("paths", nargs="*", help="要解密的文件或目录（可一次指定多个）")
    parser.add_argument("-o", "--output", metavar="DIR", help="输出目录（默认输出到源文件所在目录）")
    parser.add_argument("-r", "--recursive", action="store_true", help="递归处理目录中的子目录")
    parser.add_argument("--overwrite", action="store_true", help="覆盖已存在的输出文件（默认跳过）")
    parser.add_argument("--rename", action="store_true",
                        help="按歌曲信息重命名为“歌名 - 歌手.后缀”（目前仅网易云 NCM 可读取内嵌信息）")
    parser.add_argument("--no-tag", dest="tag", action="store_false",
                        help="不把网易云 NCM 内嵌的歌曲信息/封面写入解密后的文件（需 mutagen）")
    parser.add_argument("--playauth", metavar="STR", help="汽水音乐 PlayAuth（spade_a）字符串，用于解密 CENC 加密音频")
    parser.add_argument("--soda-key", metavar="HEX", help="汽水音乐 16 字节 AES 密钥（32 位十六进制），与 --playauth 二选一")
    fmt_grp = parser.add_argument_group("输出格式与品质（自动识别源文件品质，可转码/转换格式；转码需要 ffmpeg）")
    fmt_grp.add_argument("--format", default="original", choices=("original", "mp3", "wav", "flac", "m4a", "aac", "ogg", "opus"),
                         help="输出格式：original=保持原格式（默认），或 mp3 / wav / flac / m4a / aac / ogg / opus")
    fmt_grp.add_argument("--quality", default="auto", choices=("auto", "normal", "high", "excellent", "lossless"),
                         help="输出品质：auto=自动保持源品质（默认）/ normal=普通 / high=高品 / excellent=优品 / lossless=无损")
    fmt_grp.add_argument("--yes", "-y", action="store_true", help="低音质转高音质时不再询问确认，直接继续")
    parser.add_argument("--info", nargs="+", metavar="文件", help="只识别并显示音乐文件的品质（普通/高品/优品/无损），不做处理")
    soda_grp = parser.add_argument_group("汽水音乐在线功能（公开接口，无需登录）")
    soda_grp.add_argument("--soda-search", metavar="关键词", help="按歌名/歌手搜索汽水音乐曲目并列出候选（含曲目 ID、是否会员）")
    soda_grp.add_argument("--soda-parse", metavar="链接或ID", help="解析汽水分享链接/曲目 ID，显示歌名、歌手、可用音质与是否仅试听")
    soda_grp.add_argument("--soda-get", metavar="链接或ID", help="解析并下载汽水音频（免费曲目=完整 m4a；会员曲目公开接口只有试听片段）")
    soda_grp.add_argument("--soda-cache", nargs="?", const="__auto__", metavar="目录",
                          help="扫描汽水音乐电脑版缓存目录 LunaCacheV2（entries.db + *.bin）并自动批量解密；不填目录则自动探测")
    soda_grp.add_argument("--soda-quality", default="best", choices=("best", "highest", "higher", "medium"),
                          help="--soda-get 的音质偏好（默认 best=最高可用）")
    parser.add_argument("-q", "--quiet", action="store_true", help="安静模式，只输出失败信息与汇总")
    parser.add_argument("-V", "--version", action="version", version="music_unlock.py " + VERSION)
    parser.add_argument("--list-formats", action="store_true", help="列出支持的文件格式后退出")
    parser.set_defaults(tag=True)
    args = parser.parse_args(argv)

    if args.list_formats:
        _print_formats()
        return 0
    rc = _soda_cli(args)
    if rc is not None:
        return rc
    soda_key = None
    if args.soda_key:
        ks = args.soda_key.strip().lower()
        if not re.fullmatch(r"[0-9a-f]{32}", ks):
            print("--soda-key 必须是 32 位十六进制字符串（16 字节）", file=sys.stderr)
            return 2
        soda_key = bytes.fromhex(ks)
    elif args.playauth:
        try:
            soda_key = decode_soda_playauth(args.playauth)
        except DecryptError as e:
            print("PlayAuth 解析失败：%s" % e, file=sys.stderr)
            return 2

    if args.info:
        return _cmd_info(args, soda_key)
    if not args.paths:
        parser.print_help()
        return 0

    if args.output:
        try:
            os.makedirs(args.output, exist_ok=True)
        except OSError as e:
            print("无法创建输出目录 %s：%s" % (args.output, e), file=sys.stderr)
            return 2
        if not os.path.isdir(args.output):
            print("输出路径不是目录：%s" % args.output, file=sys.stderr)
            return 2

    # 提供汽水音乐密钥时，目录扫描也包含其缓存常见的 .m4a/.mp4/.bin 扩展名
    extra_exts = ("m4a", "mp4", "bin") if soda_key else ()
    if _conversion_requested(args):
        extra_exts = tuple(extra_exts) + PLAIN_AUDIO_EXTS  # 要转码/转换格式时，普通音频文件也纳入目录扫描
    files, missing = _collect_files(args.paths, args.recursive, extra_exts)
    fail = 0
    for p in missing:
        print("失败：路径不存在 -> %s" % p, file=sys.stderr)
        fail += 1
    if not files and not missing:
        print("没有找到可处理的加密音乐文件。可用 --list-formats 查看支持的扩展名。")
        return 0

    if _conversion_requested(args):
        upgrades = _scan_quality_upgrades(files, soda_key, args.format, args.quality)
        if upgrades:
            msg = quality_upgrade_warning(upgrades)
            head, _sep, _tail = msg.partition("是否仍要继续？")
            print(head.rstrip())
            if not args.yes:
                if sys.stdin.isatty():
                    try:
                        ans = input("是否仍要继续？[y/N] ").strip().lower()
                    except EOFError:
                        ans = ""
                    if ans not in ("y", "yes", "是"):
                        print("已取消：不把低音质文件转成更高品质。")
                        return 0
                else:
                    print("（非交互环境，继续执行；加 --yes 可跳过确认）")
            print()

    t_all = time.time()
    ok = skip = 0
    total = len(files)
    for idx, src in enumerate(files, 1):
        label = "[%d/%d]" % (idx, total)
        try:
            status, out_path, size, desc, dt, tagged = _process_file(src, args, soda_key)
            if status == "ok":
                ok += 1
                if not args.quiet:
                    extra = "，已写入标签" if tagged else ""
                    print("%s 成功  %s -> %s  （%s，%s，%.2fs%s）" % (
                        label, os.path.basename(src), out_path, desc, _fmt_size(size), dt, extra))
            else:
                skip += 1
                if not args.quiet:
                    print("%s 跳过  %s：目标文件已存在（%s），加 --overwrite 可覆盖" % (
                        label, os.path.basename(src), out_path))
        except NotEncrypted as e:
            skip += 1
            if not args.quiet:
                print("%s 跳过  %s：已是标准音频（.%s），无需解密" % (label, os.path.basename(src), e))
        except DecryptError as e:
            fail += 1
            print("%s 失败  %s：%s" % (label, src, e), file=sys.stderr)
        except KeyboardInterrupt:
            print("\n已取消。", file=sys.stderr)
            return 130
        except Exception as e:  # 未预料的错误：给出文件名与异常信息，继续处理其余文件
            fail += 1
            print("%s 失败  %s：%s: %s" % (label, src, type(e).__name__, e), file=sys.stderr)

    if not args.quiet or fail:
        print("完成：共 %d 个文件，成功 %d，跳过 %d，失败 %d，用时 %.2fs" % (
            total, ok, skip, fail, time.time() - t_all))
    return 0 if fail == 0 else 1



# ============================================================================
# 图形界面（tkinter，标准库自带，无额外依赖）
# ============================================================================

import queue
import subprocess
import threading

try:
    import tkinter as tk
    from tkinter import ttk, filedialog, messagebox
    from tkinter import font as tkfont
except Exception as _tk_err:  # pragma: no cover
    sys.stderr.write("无法启动图形界面：当前 Python 缺少 tkinter（%s）\n" % _tk_err)
    sys.stderr.write("可改用命令行版：python3 music_unlock.py --help\n")
    sys.exit(1)


_GUI_FILE_TYPES = [
    ("音乐文件（加密 / 普通音频）", "*.ncm *.uc *.qmc* *.mflac *.mflac0 *.mflach *.mgg *.mgg0 *.mgg1 *.mggl *.mmp4 "
                     "*.tkm *.bkc* *.kgm *.kgma *.vpr *.kwm *.xm *.mg3d *.tm0 *.tm2 *.tm3 *.tm6 "
                     "*.cache *.mdl *.m4a *.mp4 *.bin "
                     "*.mp3 *.wav *.flac *.aac *.ogg *.opus *.wma *.ape *.aiff *.aif *.dsf *.wv"),
    ("加密音乐文件", "*.ncm *.uc *.qmc* *.mflac *.mflac0 *.mflach *.mgg *.mgg0 *.mgg1 *.mggl *.mmp4 "
                     "*.tkm *.bkc* *.kgm *.kgma *.vpr *.kwm *.xm *.mg3d *.tm0 *.tm2 *.tm3 *.tm6 *.cache *.mdl"),
    ("普通音频（转码/转换格式）", "*.mp3 *.wav *.flac *.m4a *.aac *.ogg *.opus *.wma *.ape *.aiff *.aif *.dsf"),
    ("所有文件", "*.*"),
]

# 输出格式 / 品质 下拉框选项：显示文本 ↔ 内部值
_GUI_FMTS = [
    ("原格式（不转换）", "original"),
    ("MP3 (.mp3)", "mp3"),
    ("WAV (.wav)", "wav"),
    ("FLAC (.flac)", "flac"),
    ("M4A / AAC (.m4a)", "m4a"),
    ("AAC (.aac)", "aac"),
    ("OGG Vorbis (.ogg)", "ogg"),
    ("OPUS (.opus)", "opus"),
]
_GUI_QUALS = [
    ("自动（保持源品质）", "auto"),
    ("普通（≈128kbps MP3）", "normal"),
    ("高品（≈192kbps MP3）", "high"),
    ("优品（≈320kbps MP3）", "excellent"),
    ("无损（FLAC / WAV）", "lossless"),
]

_GUI_EXTRA_EXTS = ("m4a", "mp4", "bin", "mdl")


def _gui_kind_of(path):
    """给列表里的文件显示一个粗略的平台/类型标签。"""
    ext = _ext_of(os.path.basename(path))
    if ext in ("ncm", "uc"):
        return "网易云"
    if ext in _QMC_EXTS or (ext.startswith("qmc") and ext[3:].isdigit()) or ext in ("tkm", "tm0", "tm2", "tm3", "tm6", "cache"):
        return "QQ音乐"
    if ext in ("kgm", "kgma", "vpr", "kgg"):
        return "酷狗"
    if ext == "kwm":
        return "酷我"
    if ext == "xm":
        return "虾米"
    if ext == "mg3d":
        return "咪咕"
    if ext == "mdl":
        return "汽水/未知"
    if ext in ("m4a", "mp4", "bin"):
        return "M4A/缓存"
    if ext in ("mp3", "flac", "wav", "ogg", "aac", "wma", "ape", "dff", "opus", "aiff", "aif", "dsf", "wv"):
        return "普通音频"
    return ext.upper() if ext else "未知"


class MusicUnlockApp(object):
    """音乐解密工具的图形界面。"""

    def __init__(self, root):
        self.root = root
        root.title("音乐解密工具 music_unlock %s" % VERSION)
        root.geometry("1180x850")
        root.minsize(980, 700)

        self.sources = []      # [("file"|"dir", 绝对路径)]
        self.files = []        # 展开后的待处理文件列表
        self.row_ids = []      # Treeview 行 id，与 self.files 一一对应
        self.q = queue.Queue()
        self.running = False
        self.stop_event = threading.Event()
        self.counts = {"ok": 0, "skip": 0, "fail": 0}
        self.last_out_dir = None
        self._tagged_hint_shown = False
        self.quality_cache = {}       # 路径 -> {"_size","_mtime", ...品质识别结果}
        self._quality_inflight = set()

        self.out_dir_var = tk.StringVar()
        self.recursive_var = tk.BooleanVar(value=True)
        self.overwrite_var = tk.BooleanVar(value=False)
        self.rename_var = tk.BooleanVar(value=False)
        self.tag_var = tk.BooleanVar(value=True)
        self.fmt_var = tk.StringVar(value=_GUI_FMTS[0][0])
        self.qual_var = tk.StringVar(value=_GUI_QUALS[0][0])
        self.playauth_var = tk.StringVar()
        self.sodakey_var = tk.StringVar()
        self.progress_text_var = tk.StringVar(value="0 / 0")
        self.status_var = tk.StringVar(value="就绪：添加要解密的音乐文件，然后点“开始解密”。")

        self._setup_style()
        self._build_ui()
        root.protocol("WM_DELETE_WINDOW", self._on_close)
        root.after(100, self._poll_queue)

    # ------------------------------------------------------------------ 样式
    def _setup_style(self):
        style = ttk.Style(self.root)
        try:
            names = style.theme_names()
            for cand in ("vista", "aqua", "clam"):
                if cand in names:
                    style.theme_use(cand)
                    break
        except Exception:
            pass
        try:
            fams = set(tkfont.families(self.root))
        except Exception:
            fams = set()
        fam = None
        for cand in ("Microsoft YaHei UI", "Microsoft YaHei", "PingFang SC", "Hiragino Sans GB",
                     "Noto Sans CJK SC", "Source Han Sans SC", "WenQuanYi Micro Hei"):
            if cand in fams:
                fam = cand
                break
        self.font_family = fam
        if fam:
            try:
                for name in ("TkDefaultFont", "TkTextFont", "TkMenuFont", "TkHeadingFont", "TkCaptionFont"):
                    tkfont.nametofont(name).configure(family=fam, size=10)
            except Exception:
                pass
        try:
            style.configure("Treeview", rowheight=28)
            if fam:
                style.configure("Treeview", font=(fam, 10))
                style.configure("Treeview.Heading", font=(fam, 10, "bold"))
                style.configure("Title.TLabel", font=(fam, 18, "bold"))
                style.configure("Sub.TLabel", font=(fam, 10))
                style.configure("Hint.TLabel", font=(fam, 9))
                style.configure("Big.TButton", font=(fam, 11, "bold"))
        except Exception:
            pass

    # ------------------------------------------------------------------ 布局
    def _build_ui(self):
        root = self.root
        root.columnconfigure(0, weight=1)
        root.rowconfigure(0, weight=1)

        outer = ttk.Frame(root, padding=(14, 12, 14, 10))
        outer.grid(row=0, column=0, sticky="nsew")
        outer.columnconfigure(0, weight=1)
        outer.rowconfigure(1, weight=1)
        outer.rowconfigure(4, weight=1)

        # ---- 标题 ----
        head = ttk.Frame(outer)
        head.grid(row=0, column=0, sticky="ew", pady=(0, 8))
        ttk.Label(head, text="音乐解密工具", style="Title.TLabel").pack(side="left")
        ttk.Label(head, text="   music_unlock %s" % VERSION, style="Sub.TLabel").pack(side="left", anchor="s", pady=(0, 4))
        ttk.Label(head, text="网易云 · QQ音乐 · 酷狗 · 酷我 · 虾米 · 咪咕 · 汽水音乐",
                  style="Sub.TLabel").pack(side="right", anchor="s", pady=(0, 4))

        # ---- 文件列表 ----
        lf_files = ttk.LabelFrame(outer, text=" 待解密的文件 ", padding=(10, 6, 10, 10))
        lf_files.grid(row=1, column=0, sticky="nsew")
        lf_files.columnconfigure(0, weight=1)
        lf_files.rowconfigure(1, weight=1)

        bar = ttk.Frame(lf_files)
        bar.grid(row=0, column=0, sticky="ew", pady=(0, 6))
        self.btn_add_files = ttk.Button(bar, text="＋ 添加文件", command=self._add_files)
        self.btn_add_files.pack(side="left")
        self.btn_add_dir = ttk.Button(bar, text="＋ 添加文件夹", command=self._add_folder)
        self.btn_add_dir.pack(side="left", padx=(8, 0))
        self.btn_clear = ttk.Button(bar, text="清空列表", command=self._clear_list)
        self.btn_clear.pack(side="left", padx=(8, 0))
        ttk.Label(bar, text="（可多选批量添加：加密音乐或 mp3/flac/wav/m4a 等普通音频）", style="Hint.TLabel").pack(side="right")

        tv_frame = ttk.Frame(lf_files)
        tv_frame.grid(row=1, column=0, sticky="nsew")
        tv_frame.columnconfigure(0, weight=1)
        tv_frame.rowconfigure(0, weight=1)
        self.tree = ttk.Treeview(tv_frame, columns=("name", "kind", "quality", "status"), show="headings", selectmode="extended")
        self.tree.heading("name", text="文件名")
        self.tree.heading("kind", text="平台/类型")
        self.tree.heading("quality", text="品质（自动识别）")
        self.tree.heading("status", text="状态")
        self.tree.column("name", width=345, minwidth=200, stretch=True, anchor="w")
        self.tree.column("kind", width=85, minwidth=75, stretch=False, anchor="center")
        self.tree.column("quality", width=275, minwidth=180, stretch=False, anchor="w")
        self.tree.column("status", width=350, minwidth=200, stretch=True, anchor="w")
        vsb = ttk.Scrollbar(tv_frame, orient="vertical", command=self.tree.yview)
        self.tree.configure(yscrollcommand=vsb.set)
        self.tree.grid(row=0, column=0, sticky="nsew")
        vsb.grid(row=0, column=1, sticky="ns")
        self.tree.tag_configure("ok", foreground="#1a7f37")
        self.tree.tag_configure("fail", foreground="#c62828")
        self.tree.tag_configure("skip", foreground="#9a6700")
        self.tree.tag_configure("doing", foreground="#0b57d0")
        self.tree.tag_configure("wait", foreground="#444444")

        # ---- 选项 ----
        lf_opt = ttk.LabelFrame(outer, text=" 选项 ", padding=(10, 6, 10, 10))
        lf_opt.grid(row=2, column=0, sticky="ew", pady=(10, 0))
        lf_opt.columnconfigure(1, weight=1)

        ttk.Label(lf_opt, text="输出目录：").grid(row=0, column=0, sticky="w", pady=2)
        row_out = ttk.Frame(lf_opt)
        row_out.grid(row=0, column=1, columnspan=2, sticky="ew", pady=2)
        row_out.columnconfigure(0, weight=1)
        self.ent_out = ttk.Entry(row_out, textvariable=self.out_dir_var)
        self.ent_out.grid(row=0, column=0, sticky="ew")
        ttk.Button(row_out, text="浏览…", command=self._choose_out_dir, width=8).grid(row=0, column=1, padx=(6, 0))
        ttk.Label(lf_opt, text="（留空 = 输出到每个文件所在目录）", style="Hint.TLabel").grid(row=1, column=1, sticky="w")

        row_chk = ttk.Frame(lf_opt)
        row_chk.grid(row=2, column=0, columnspan=3, sticky="ew", pady=(6, 2))
        ttk.Checkbutton(row_chk, text="递归子文件夹", variable=self.recursive_var,
                        command=self._on_recursive_toggle).pack(side="left")
        ttk.Checkbutton(row_chk, text="覆盖已存在的文件", variable=self.overwrite_var).pack(side="left", padx=(18, 0))
        ttk.Checkbutton(row_chk, text="按“歌名 - 歌手”重命名（网易云 NCM）", variable=self.rename_var).pack(side="left", padx=(18, 0))
        ttk.Checkbutton(row_chk, text="把歌名/封面写入文件（网易云 NCM，需 mutagen）", variable=self.tag_var).pack(side="left", padx=(18, 0))

        row_fmt = ttk.Frame(lf_opt)
        row_fmt.grid(row=3, column=0, columnspan=3, sticky="ew", pady=(6, 0))
        ttk.Label(row_fmt, text="输出格式：").pack(side="left")
        self.cmb_fmt = ttk.Combobox(row_fmt, textvariable=self.fmt_var, state="readonly", width=19,
                                    values=[a for a, _ in _GUI_FMTS])
        self.cmb_fmt.pack(side="left", padx=(4, 14))
        ttk.Label(row_fmt, text="输出品质：").pack(side="left")
        self.cmb_qual = ttk.Combobox(row_fmt, textvariable=self.qual_var, state="readonly", width=23,
                                     values=[a for a, _ in _GUI_QUALS])
        self.cmb_qual.pack(side="left", padx=(4, 0))
        ttk.Label(lf_opt,
                  text="说明：添加文件后自动识别源品质（显示在“品质”列）。若源品质低于所选目标品质（如 普通 128kbps → 优品 320kbps / 无损），"
                       "会弹窗提醒“低音质转成高品音质格式，音质不会提升，且文件占用会加大”并列出这些文件；WAV/FLAC 本身即无损。转码需要 ffmpeg（放同目录或加入 PATH）。",
                  style="Hint.TLabel", wraplength=1080, justify="left").grid(row=4, column=0, columnspan=3, sticky="w", pady=(3, 0))

        row_soda = ttk.Frame(lf_opt)
        row_soda.grid(row=5, column=0, columnspan=3, sticky="ew", pady=(6, 0))
        ttk.Label(row_soda, text="汽水音乐：PlayAuth").pack(side="left")
        self.btn_soda_online = ttk.Button(row_soda, text="汽水在线取歌 / 缓存解密…", command=self._open_soda_dialog)
        self.btn_soda_online.pack(side="right")
        self.ent_playauth = ttk.Entry(row_soda, textvariable=self.playauth_var, width=40)
        self.ent_playauth.pack(side="left", padx=(6, 12))
        ttk.Label(row_soda, text="或密钥（32 位 hex）").pack(side="left")
        self.ent_sodakey = ttk.Entry(row_soda, textvariable=self.sodakey_var, width=28)
        self.ent_sodakey.pack(side="left", padx=(6, 0))
        ttk.Label(lf_opt, text="（本地解密汽水 CENC 文件时填写；不知道 PlayAuth 从哪来就点右边“汽水在线取歌 / 缓存解密…”，可免登录取歌或自动读电脑版缓存里的 PlayAuth）",
                  style="Hint.TLabel").grid(row=6, column=0, columnspan=3, sticky="w", pady=(2, 0))

        # ---- 操作区 ----
        act = ttk.Frame(outer)
        act.grid(row=3, column=0, sticky="ew", pady=(10, 6))
        act.columnconfigure(2, weight=1)
        self.btn_start = ttk.Button(act, text="▶  开始解密", style="Big.TButton", command=self._start)
        self.btn_start.grid(row=0, column=0, sticky="w", ipadx=10, ipady=4)
        self.btn_stop = ttk.Button(act, text="■  停止", command=self._stop, state="disabled")
        self.btn_stop.grid(row=0, column=1, sticky="w", padx=(8, 14))
        self.progress = ttk.Progressbar(act, mode="determinate", maximum=100, value=0)
        self.progress.grid(row=0, column=2, sticky="ew")
        ttk.Label(act, textvariable=self.progress_text_var, width=10, anchor="e").grid(row=0, column=3, padx=(8, 0))
        self.btn_open_out = ttk.Button(act, text="打开输出目录", command=self._open_output_dir, state="disabled")
        self.btn_open_out.grid(row=0, column=4, padx=(12, 0))

        # ---- 日志 ----
        lf_log = ttk.LabelFrame(outer, text=" 日志 ", padding=(10, 6, 10, 8))
        lf_log.grid(row=4, column=0, sticky="nsew")
        lf_log.columnconfigure(0, weight=1)
        lf_log.rowconfigure(0, weight=1)
        self.txt_log = tk.Text(lf_log, height=8, wrap="word", relief="flat", state="disabled",
                               background="#fbfbfb", padx=8, pady=6)
        self.txt_log.grid(row=0, column=0, sticky="nsew")
        log_vsb = ttk.Scrollbar(lf_log, orient="vertical", command=self.txt_log.yview)
        self.txt_log.configure(yscrollcommand=log_vsb.set)
        log_vsb.grid(row=0, column=1, sticky="ns")

        # ---- 状态栏 ----
        status = ttk.Frame(outer)
        status.grid(row=5, column=0, sticky="ew", pady=(8, 0))
        status.columnconfigure(0, weight=1)
        ttk.Label(status, textvariable=self.status_var, anchor="w").grid(row=0, column=0, sticky="ew")

    # ------------------------------------------------------------------ 列表维护
    def _log(self, text):
        self.txt_log.configure(state="normal")
        self.txt_log.insert("end", text + "\n")
        self.txt_log.see("end")
        self.txt_log.configure(state="disabled")

    def _on_recursive_toggle(self):
        if self.running:
            return
        if any(kind == "dir" for kind, _ in self.sources):
            self._refresh_list()

    def _add_files(self):
        if self.running:
            return
        paths = filedialog.askopenfilenames(title="选择要解密的加密音乐文件", filetypes=_GUI_FILE_TYPES)
        if paths:
            self._add_paths(list(paths))

    def _add_folder(self):
        if self.running:
            return
        d = filedialog.askdirectory(title="选择包含加密音乐文件的文件夹", mustexist=True)
        if d:
            self._add_paths([d])

    def _add_paths(self, paths):
        added = 0
        for p in paths:
            ap = os.path.abspath(p)
            if os.path.isdir(ap):
                item = ("dir", ap)
            elif os.path.isfile(ap):
                item = ("file", ap)
            else:
                self._log("路径不存在：%s" % p)
                continue
            if item not in self.sources:
                self.sources.append(item)
                added += 1
        if added:
            self._refresh_list()

    def _clear_list(self):
        if self.running:
            return
        self.sources = []
        self._refresh_list()

    def _refresh_list(self):
        if self.running:
            return
        files = []
        seen = set()
        has_soda = bool(self.sodakey_var.get().strip() or self.playauth_var.get().strip())
        extra = _GUI_EXTRA_EXTS if has_soda else ()
        for kind, path in self.sources:
            if kind == "file":
                cand = [path]
            else:
                cand, missing = _collect_files([path], self.recursive_var.get(), extra)
                for m in missing:
                    self._log("路径不存在：%s" % m)
            for f in cand:
                af = os.path.abspath(f)
                if af not in seen:
                    seen.add(af)
                    files.append(af)
        self.files = files
        self.tree.delete(*self.tree.get_children())
        self.row_ids = []
        for f in files:
            iid = self.tree.insert("", "end", values=(os.path.basename(f), _gui_kind_of(f), self._quality_text(f), "等待处理"), tags=("wait",))
            self.row_ids.append(iid)
        self.progress.configure(maximum=max(1, len(files)), value=0)
        self.progress_text_var.set("0 / %d" % len(files))
        self.status_var.set("已添加 %d 个文件，正在后台识别品质…" % len(files) if files else "就绪：添加要解密的音乐文件（支持批量），然后点“开始解密”。")
        self.btn_open_out.configure(state="normal" if self.last_out_dir else "disabled")
        if files:
            self._ensure_quality_scan()

    # ------------------------------------------------------------------ 品质识别 / 低音质提醒
    def _fmt_choice(self):
        i = self.cmb_fmt.current()
        return _GUI_FMTS[i][1] if 0 <= i < len(_GUI_FMTS) else "original"

    def _qual_choice(self):
        i = self.cmb_qual.current()
        return _GUI_QUALS[i][1] if 0 <= i < len(_GUI_QUALS) else "auto"

    def _cached_quality(self, path):
        ent = self.quality_cache.get(path)
        if ent is None:
            return None
        try:
            st = os.stat(path)
        except OSError:
            return ent
        if ent.get("_size") == st.st_size and abs((ent.get("_mtime") or 0) - st.st_mtime) < 1e-6:
            return ent
        return None

    def _quality_text(self, path):
        ent = self._cached_quality(path)
        if ent is None:
            return "识别中…"
        return ent.get("label") or "未知"

    def _current_soda_key(self):
        try:
            if self.sodakey_var.get().strip():
                ks = self.sodakey_var.get().strip().lower()
                if re.fullmatch(r"[0-9a-f]{32}", ks):
                    return bytes.fromhex(ks)
                return None
            if self.playauth_var.get().strip():
                return decode_soda_playauth(self.playauth_var.get())
        except Exception:
            return None
        return None

    def _update_quality_cell(self, path, text):
        try:
            idx = self.files.index(path)
        except ValueError:
            return
        if 0 <= idx < len(self.row_ids):
            iid = self.row_ids[idx]
            vals = self.tree.item(iid, "values")
            if vals:
                status = vals[3] if len(vals) > 3 else "等待处理"
                self.tree.item(iid, values=(vals[0], vals[1], text, status))

    def _refresh_quality_cells(self):
        for i, f in enumerate(self.files):
            if i < len(self.row_ids):
                iid = self.row_ids[i]
                vals = self.tree.item(iid, "values")
                if vals:
                    self.tree.item(iid, values=(vals[0], vals[1], self._quality_text(f), vals[3] if len(vals) > 3 else "等待处理"))

    def _ensure_quality_scan(self):
        """后台线程识别列表里每个文件的源品质（自动判定 普通/高品/优品/无损）。"""
        pending = [f for f in self.files
                   if f not in self._quality_inflight and self._cached_quality(f) is None]
        if not pending:
            return
        self._quality_inflight.update(pending)
        soda_key = self._current_soda_key()

        def work():
            for pth in pending:
                try:
                    with open(pth, "rb") as f:
                        data = f.read()
                    size, mtime = os.path.getsize(pth), os.path.getmtime(pth)
                    try:
                        audio, _ext, _info, _desc = decrypt_data(data, _ext_of(pth), soda_key)
                    except NotEncrypted:
                        audio = data
                    except DecryptError as e:
                        msg = str(e)
                        txt = "加密（需密钥，解密后识别）" if ("密钥" in msg or "PlayAuth" in msg) else "加密（解密后识别）"
                        self.q.put(("quality", pth, txt, None, size, mtime))
                        continue
                    q = detect_audio_quality(audio)
                    self.q.put(("quality", pth, q["label"], q, size, mtime))
                except Exception as e:
                    self.q.put(("quality", pth, "未知（%s）" % type(e).__name__, None, 0, 0))

        threading.Thread(target=work, daemon=True).start()

    def _get_src_quality_sync(self, path, soda_key):
        """同步取源品质（缓存未命中则现场解密识别），用于开始前的“低→高”提醒检查。"""
        ent = self._cached_quality(path)
        if ent is not None:
            return ent
        txt = "未知"
        q = None
        size, mtime = 0, 0
        try:
            size, mtime = os.path.getsize(path), os.path.getmtime(path)
            with open(path, "rb") as f:
                data = f.read()
            audio = None
            try:
                audio, _ext, _info, _desc = decrypt_data(data, _ext_of(path), soda_key)
            except NotEncrypted:
                audio = data
            except DecryptError as e:
                msg = str(e)
                txt = "加密（需密钥，解密后识别）" if ("密钥" in msg or "PlayAuth" in msg) else "加密（解密后识别）"
            if audio is not None:
                q = detect_audio_quality(audio)
                txt = q["label"]
        except Exception as e:
            txt = "未知（%s）" % type(e).__name__
        if q is None:
            q = {"container": "", "codec": "", "lossless": False, "bitrate": 0, "sample_rate": 0,
                 "bit_depth": 0, "channels": 0, "duration": 0, "tier": "unknown", "tier_cn": "未知", "label": txt}
        ent = dict(q)
        ent["_size"], ent["_mtime"] = size, mtime
        self.quality_cache[path] = ent
        self._update_quality_cell(path, txt)
        return ent

    def _collect_quality_upgrades(self, soda_key, out_format, quality):
        """返回 [(文件名, 源品质, 目标plan)]：源品质低于所选目标品质的文件。"""
        upgrades = []
        for f in self.files:
            src_q = self._get_src_quality_sync(f, soda_key)
            plan = resolve_target(src_q, out_format, quality)
            if is_quality_upgrade(src_q, plan):
                upgrades.append((os.path.basename(f), src_q, plan))
        return upgrades

    def _choose_out_dir(self):
        d = filedialog.askdirectory(title="选择输出目录")
        if d:
            self.out_dir_var.set(d)

    # ------------------------------------------------------------------ 开始 / 停止
    def _start(self):
        if self.running:
            return
        # 重新展开一次文件列表（应用最新的递归/汽水密钥选项）
        self._refresh_list()
        if not self.files:
            messagebox.showinfo("没有文件", "请先添加要解密的音乐文件或文件夹。", parent=self.root)
            return

        soda_key = None
        try:
            if self.sodakey_var.get().strip():
                ks = self.sodakey_var.get().strip().lower()
                if not re.fullmatch(r"[0-9a-f]{32}", ks):
                    raise DecryptError("“密钥”必须是 32 位十六进制字符串（16 字节）")
                soda_key = bytes.fromhex(ks)
            elif self.playauth_var.get().strip():
                soda_key = decode_soda_playauth(self.playauth_var.get())
        except DecryptError as e:
            messagebox.showerror("汽水音乐参数错误", str(e), parent=self.root)
            return

        out_dir = self.out_dir_var.get().strip()
        if out_dir:
            try:
                os.makedirs(out_dir, exist_ok=True)
                if not os.path.isdir(out_dir):
                    raise OSError("不是目录")
            except OSError as e:
                messagebox.showerror("输出目录不可用", "无法创建或访问输出目录：\n%s\n%s" % (out_dir, e), parent=self.root)
                return
            out_dir = os.path.abspath(out_dir)
        else:
            out_dir = None

        out_format = self._fmt_choice()
        quality = self._qual_choice()
        if out_format != "original" or quality != "auto":
            self.status_var.set("正在识别文件品质，检查是否存在“低音质转高音质”…")
            try:
                self.root.update_idletasks()
            except Exception:
                pass
            upgrades = self._collect_quality_upgrades(soda_key, out_format, quality)
            self._refresh_quality_cells()
            if upgrades:
                msg = quality_upgrade_warning(upgrades)
                if not messagebox.askyesno("低音质转高音质提醒", msg, parent=self.root):
                    self.status_var.set("已取消：不把低音质文件转成更高品质。")
                    return

        options = {
            "out_dir": out_dir,
            "overwrite": bool(self.overwrite_var.get()),
            "rename": bool(self.rename_var.get()),
            "tag": bool(self.tag_var.get()),
            "soda_key": soda_key,
            "out_format": out_format,
            "quality": quality,
        }
        self.last_out_dir = out_dir or os.path.dirname(self.files[0])
        self.running = True
        self.stop_event.clear()
        self.counts = {"ok": 0, "skip": 0, "fail": 0}
        for iid in self.row_ids:
            vals = self.tree.item(iid, "values")
            self.tree.item(iid, values=(vals[0], vals[1], vals[2] if len(vals) > 2 else "", "等待处理"), tags=("wait",))
        self.progress.configure(maximum=max(1, len(self.files)), value=0)
        self.progress_text_var.set("0 / %d" % len(self.files))
        self.btn_start.configure(state="disabled")
        self.btn_stop.configure(state="normal")
        self.btn_add_files.configure(state="disabled")
        self.btn_add_dir.configure(state="disabled")
        self.btn_clear.configure(state="disabled")
        self.btn_open_out.configure(state="disabled")
        self._log("—— 开始解密，共 %d 个文件 ——" % len(self.files))
        if options["tag"] and not _mutagen_available():
            self._log("提示：未检测到 mutagen，网易云 NCM 的歌名/封面将不会写入文件（pip install mutagen 可启用）。")
        t = threading.Thread(target=self._worker, args=(list(self.files), options), daemon=True)
        t.start()

    def _stop(self):
        if not self.running:
            return
        self.stop_event.set()
        self.btn_stop.configure(state="disabled")
        self.status_var.set("正在停止：当前文件完成后停止…")

    def _worker(self, files, opt):
        q = self.q
        stop_event = self.stop_event
        out_dir = opt["out_dir"]
        overwrite = opt["overwrite"]
        rename = opt["rename"]
        tag = opt["tag"]
        soda_key = opt["soda_key"]
        out_format = opt.get("out_format", "original")
        quality = opt.get("quality", "auto")
        want_convert = (out_format != "original" or quality != "auto")
        for i, path in enumerate(files):
            if stop_event.is_set():
                break
            q.put(("start", i))
            t0 = time.time()
            try:
                with open(path, "rb") as f:
                    data = f.read()
                stem, ext_in = os.path.splitext(os.path.basename(path))
                try:
                    audio, out_ext, info, desc = decrypt_data(data, ext_in[1:].lower(), soda_key)
                    encrypted = True
                except NotEncrypted:
                    if not want_convert:
                        raise
                    encrypted = False
                    audio, out_ext, info, desc = data, ext_in[1:].lower(), None, "标准音频"
                if want_convert:
                    src_q = detect_audio_quality(audio)
                    try:
                        q.put(("quality", path, src_q["label"], src_q, os.path.getsize(path), os.path.getmtime(path)))
                    except OSError:
                        pass
                    plan = resolve_target(src_q, out_format, quality)
                    if plan["convert"]:
                        converted = convert_audio_bytes(audio, out_ext, plan, src_q)
                        desc = "%s %s（源：%s）" % ("解密并转为" if encrypted else "转为",
                                                  plan_target_label(plan), src_q["label"])
                        audio = converted
                        out_ext = plan["format"]
                    else:
                        desc = "%s（已是目标品质 %s，未转码）" % (desc, plan_target_label(plan))
                if rename and info and info.get("title"):
                    name = info["title"]
                    if info.get("artists"):
                        name += " - " + ", ".join(info["artists"])
                    stem = _sanitize_filename(name)
                base_dir = out_dir if out_dir else os.path.dirname(os.path.abspath(path))
                out_path = os.path.join(base_dir, stem + "." + out_ext)
                if os.path.abspath(out_path) == os.path.abspath(path):
                    raise DecryptError("输出路径与源文件相同，已取消")
                if os.path.exists(out_path) and not overwrite:
                    q.put(("done", i, "skip", "跳过：目标已存在（可勾选“覆盖已存在的文件”）", path))
                    continue
                tmp_path = out_path + ".part"
                try:
                    with open(tmp_path, "wb") as f:
                        f.write(audio)
                    os.replace(tmp_path, out_path)
                finally:
                    if os.path.exists(tmp_path):
                        try:
                            os.remove(tmp_path)
                        except OSError:
                            pass
                extra = ""
                if tag and info and (info.get("title") or info.get("artists") or info.get("album") or info.get("cover")):
                    if _mutagen_available() and _write_tags(out_path, out_ext, info):
                        extra = "，标签已写入"
                msg = "成功 → %s  （%s，%s，%.2fs%s）" % (
                    os.path.basename(out_path), desc, _fmt_size(len(audio)), time.time() - t0, extra)
                q.put(("done", i, "ok", msg, path))
            except NotEncrypted as e:
                q.put(("done", i, "skip", "跳过：已是标准音频（.%s），无需解密" % e, path))
            except DecryptError as e:
                q.put(("done", i, "fail", "失败：%s" % e, path))
            except Exception as e:  # 未预料的错误：记录并继续处理其余文件
                q.put(("done", i, "fail", "失败：%s: %s" % (type(e).__name__, e), path))
        q.put(("finished", stop_event.is_set()))

    # ------------------------------------------------------------------ 事件轮询（UI 线程）
    def _poll_queue(self):
        try:
            while True:
                ev = self.q.get_nowait()
                kind = ev[0]
                if kind == "quality":
                    _, path, text, qdict, qsize, qmtime = ev
                    self._quality_inflight.discard(path)
                    ent = dict(qdict) if qdict else {"tier": "unknown", "label": text, "container": "",
                                                     "lossless": False, "bitrate": 0}
                    ent["_size"], ent["_mtime"] = qsize, qmtime
                    self.quality_cache[path] = ent
                    self._update_quality_cell(path, ent.get("label") or text)
                    continue
                if kind == "start":
                    i = ev[1]
                    if i < len(self.row_ids):
                        iid = self.row_ids[i]
                        vals = self.tree.item(iid, "values")
                        self.tree.item(iid, values=(vals[0], vals[1], vals[2] if len(vals) > 2 else "", "解密中…"), tags=("doing",))
                        self.tree.see(iid)
                    self.status_var.set("正在解密：%s（%d / %d）" % (os.path.basename(self.files[i]), i + 1, len(self.files)))
                elif kind == "done":
                    _, i, status, msg, _path = ev
                    self.counts[status] = self.counts.get(status, 0) + 1
                    if i < len(self.row_ids):
                        iid = self.row_ids[i]
                        vals = self.tree.item(iid, "values")
                        self.tree.item(iid, values=(vals[0], vals[1], vals[2] if len(vals) > 2 else "", msg), tags=(status,))
                    self._log("[%d/%d] %s  %s" % (i + 1, len(self.files), os.path.basename(self.files[i]), msg))
                    self.progress.configure(value=i + 1)
                    self.progress_text_var.set("%d / %d" % (i + 1, len(self.files)))
                elif kind == "finished":
                    stopped = ev[1]
                    self.running = False
                    self.btn_start.configure(state="normal")
                    self.btn_stop.configure(state="disabled")
                    self.btn_add_files.configure(state="normal")
                    self.btn_add_dir.configure(state="normal")
                    self.btn_clear.configure(state="normal")
                    self.btn_open_out.configure(state="normal")
                    c = self.counts
                    summary = "%s：共 %d 个文件，成功 %d，跳过 %d，失败 %d" % (
                        "已停止" if stopped else "完成", len(self.files), c["ok"], c["skip"], c["fail"])
                    self.status_var.set(summary)
                    self._log("—— %s ——" % summary)
                    if not stopped and c["ok"]:
                        self._log("输出位置：%s" % (self.last_out_dir or ""))
        except queue.Empty:
            pass
        except Exception as e:
            # 界面回调中的意外错误不应让轮询停止
            try:
                self.status_var.set("界面更新出错：%s" % e)
            except Exception:
                pass
        try:
            self.root.after(100, self._poll_queue)
        except Exception:
            pass

    # ------------------------------------------------------------------ 其它
    def _open_soda_dialog(self):
        dlg = getattr(self, "_soda_dlg", None)
        if dlg is not None:
            try:
                if dlg.win.winfo_exists():
                    dlg.win.deiconify()
                    dlg.win.lift()
                    dlg.win.focus_set()
                    return
            except Exception:
                pass
        self._soda_dlg = SodaDialog(self)

    def _open_output_dir(self):
        d = self.last_out_dir
        if not d or not os.path.isdir(d):
            messagebox.showinfo("还没有输出目录", "还没有解密输出；可先设置“输出目录”，或解密完成后点击。", parent=self.root)
            return
        try:
            if os.name == "nt":
                os.startfile(d)  # type: ignore[attr-defined]
            elif sys.platform == "darwin":
                subprocess.Popen(["open", d])
            else:
                subprocess.Popen(["xdg-open", d])
        except Exception as e:
            messagebox.showinfo("无法打开目录", "%s\n%s" % (d, e), parent=self.root)

    def _on_close(self):
        if self.running:
            if not messagebox.askyesno("正在解密", "还有文件正在解密，确定要退出吗？", parent=self.root):
                return
            self.stop_event.set()
        self.root.destroy()


def _default_soda_out_dir():
    """在线取歌未设置输出目录时的默认保存位置。"""
    home = os.path.expanduser("~")
    for cand in ("Music", "音乐", "Downloads", "下载"):
        p = os.path.join(home, cand)
        if os.path.isdir(p):
            return os.path.join(p, "汽水下载")
    return os.path.join(home, "汽水下载")


class SodaDialog(object):
    """汽水音乐：在线取歌（免登录公开接口） + 电脑版缓存一键解密 对话框。"""

    def __init__(self, app):
        self.app = app
        self.busy = False
        self._closed = False
        self.hits = []
        self.info = None
        self._q = queue.Queue()   # 后台线程 → UI 线程（由 _poll 在主线程取出执行，Tk 跨线程调用不安全）
        self.win = tk.Toplevel(app.root)
        self.win.title("汽水音乐 · 在线取歌 / 缓存解密")
        self.win.geometry("880x680")
        self.win.minsize(780, 600)
        try:
            self.win.transient(app.root)
        except Exception:
            pass
        self.win.protocol("WM_DELETE_WINDOW", self._close)
        self._build()
        try:
            self.win.lift()
            self.win.focus_set()
        except Exception:
            pass
        self.win.after(100, self._poll)

    # ------------------------------------------------------------------ 布局
    def _build(self):
        outer = ttk.Frame(self.win, padding=(14, 12, 14, 12))
        outer.pack(fill="both", expand=True)
        outer.columnconfigure(0, weight=1)
        outer.rowconfigure(4, weight=1)

        ttk.Label(outer, text="汽水音乐 · 在线取歌 / 电脑版缓存解密", style="Title.TLabel").grid(row=0, column=0, sticky="w")
        ttk.Label(outer,
                  text="公开接口无需登录：粘贴分享链接或曲目 ID，或按歌名搜索。免费曲目可直接下完整 m4a；会员曲目公开接口只给约 60 秒试听；"
                       "整曲请用下方“电脑版缓存一键解密”（自动读取 entries.db 里的 spade，即 PlayAuth）。",
                  style="Hint.TLabel", wraplength=830, justify="left").grid(row=1, column=0, sticky="w", pady=(2, 8))

        # ---- ① 在线取歌 ----
        lf1 = ttk.LabelFrame(outer, text=" ① 在线取歌（免登录） ", padding=(10, 6, 10, 8))
        lf1.grid(row=2, column=0, sticky="ew")
        lf1.columnconfigure(1, weight=1)

        ttk.Label(lf1, text="分享链接 / 曲目 ID：").grid(row=0, column=0, sticky="w")
        self.link_var = tk.StringVar()
        self.ent_link = ttk.Entry(lf1, textvariable=self.link_var)
        self.ent_link.grid(row=0, column=1, sticky="ew", padx=(6, 6))
        self.ent_link.bind("<Return>", lambda e: self._do_parse())
        self.btn_parse = ttk.Button(lf1, text="解析", width=8, command=self._do_parse)
        self.btn_parse.grid(row=0, column=2)
        self.btn_get = ttk.Button(lf1, text="下载所选音质", width=14, command=self._do_get, state="disabled")
        self.btn_get.grid(row=0, column=3, padx=(6, 0))

        ttk.Label(lf1, text="或 搜索歌名：").grid(row=1, column=0, sticky="w", pady=(6, 0))
        self.kw_var = tk.StringVar()
        self.ent_kw = ttk.Entry(lf1, textvariable=self.kw_var)
        self.ent_kw.grid(row=1, column=1, sticky="ew", padx=(6, 6), pady=(6, 0))
        self.ent_kw.bind("<Return>", lambda e: self._do_search())
        self.btn_search = ttk.Button(lf1, text="搜索", width=8, command=self._do_search)
        self.btn_search.grid(row=1, column=2, pady=(6, 0))
        qrow = ttk.Frame(lf1)
        qrow.grid(row=1, column=3, padx=(6, 0), pady=(6, 0), sticky="e")
        ttk.Label(qrow, text="音质").pack(side="left")
        self.quality_var = tk.StringVar(value="best（最高可用）")
        self.cmb_quality = ttk.Combobox(qrow, textvariable=self.quality_var, width=16, state="readonly",
                                        values=("best（最高可用）", "highest", "higher", "medium"))
        self.cmb_quality.pack(side="left", padx=(4, 0))

        lrow = ttk.Frame(lf1)
        lrow.grid(row=2, column=0, columnspan=4, sticky="ew", pady=(6, 0))
        lrow.columnconfigure(0, weight=1)
        self.lst = tk.Listbox(lrow, height=5, activestyle="none", exportselection=False)
        self.lst.grid(row=0, column=0, sticky="ew")
        lvb = ttk.Scrollbar(lrow, orient="vertical", command=self.lst.yview)
        self.lst.configure(yscrollcommand=lvb.set)
        lvb.grid(row=0, column=1, sticky="ns")
        self.lst.bind("<<ListboxSelect>>", self._on_pick)
        ttk.Label(lf1, text="（点选或双击搜索结果即自动解析；列表里 [免费]=公开接口可拿整曲，[试听]/[会员]=只给试听片段）",
                  style="Hint.TLabel").grid(row=3, column=0, columnspan=4, sticky="w", pady=(3, 0))

        # ---- ② 缓存解密 ----
        lf2 = ttk.LabelFrame(outer, text=" ② 汽水音乐电脑版缓存一键解密（自动读取 entries.db 里的 PlayAuth） ", padding=(10, 6, 10, 8))
        lf2.grid(row=3, column=0, sticky="ew", pady=(10, 0))
        lf2.columnconfigure(1, weight=1)
        ttk.Label(lf2, text="缓存目录：").grid(row=0, column=0, sticky="w")
        self.cache_var = tk.StringVar(value=soda_default_cache_dir())
        self.ent_cache = ttk.Entry(lf2, textvariable=self.cache_var)
        self.ent_cache.grid(row=0, column=1, sticky="ew", padx=(6, 6))
        ttk.Button(lf2, text="浏览…", width=8, command=self._choose_cache).grid(row=0, column=2)
        self.btn_cache = ttk.Button(lf2, text="扫描并解密全部缓存", command=self._do_cache)
        self.btn_cache.grid(row=0, column=3, padx=(6, 0))
        ttk.Label(lf2,
                  text="默认目录：%APPDATA%\\SodaMusic\\LunaCacheV2。在汽水音乐电脑版里播放/下载过的歌会自动缓存到这里："
                       "entries.db 记录每条缓存的 spade（就是 PlayAuth），同目录 <chunkId>.bin 是加密音频，本工具自动配对解密。",
                  style="Hint.TLabel", wraplength=830, justify="left").grid(row=1, column=0, columnspan=4, sticky="w", pady=(4, 0))

        # ---- 信息 / 日志 ----
        lf3 = ttk.LabelFrame(outer, text=" 解析结果 / 日志 ", padding=(8, 4, 8, 6))
        lf3.grid(row=4, column=0, sticky="nsew", pady=(10, 0))
        lf3.columnconfigure(0, weight=1)
        lf3.rowconfigure(0, weight=1)
        self.txt = tk.Text(lf3, height=10, wrap="word", relief="flat", state="disabled",
                           background="#fbfbfb", padx=6, pady=4)
        self.txt.grid(row=0, column=0, sticky="nsew")
        tvb = ttk.Scrollbar(lf3, orient="vertical", command=self.txt.yview)
        self.txt.configure(yscrollcommand=tvb.set)
        tvb.grid(row=0, column=1, sticky="ns")

        brow = ttk.Frame(outer)
        brow.grid(row=5, column=0, sticky="ew", pady=(8, 0))
        ttk.Label(brow, text="输出目录取主界面设置（留空时：在线取歌存到 音乐/汽水下载，缓存解密存到 <缓存目录>/解密输出）。",
                  style="Hint.TLabel").pack(side="left")
        ttk.Button(brow, text="关闭", command=self._close).pack(side="right")

    # ------------------------------------------------------------------ 工具
    def _ui(self, fn):
        """后台线程投递 UI 回调；由主线程的 _poll 执行。"""
        if not self._closed:
            self._q.put(fn)

    def _poll(self):
        if self._closed:
            return
        try:
            while True:
                fn = self._q.get_nowait()
                try:
                    fn()
                except Exception:
                    pass
        except queue.Empty:
            pass
        try:
            self.win.after(100, self._poll)
        except Exception:
            pass

    def _log(self, text):
        try:
            self.txt.configure(state="normal")
            self.txt.insert("end", text + "\n")
            self.txt.see("end")
            self.txt.configure(state="disabled")
        except Exception:
            pass

    def _set_busy(self, busy):
        self.busy = busy
        st = "disabled" if busy else "normal"
        for b in (self.btn_parse, self.btn_search, self.btn_cache, self.btn_get):
            try:
                b.configure(state=st)
            except Exception:
                pass
        if not busy and self.info is None:
            try:
                self.btn_get.configure(state="disabled")
            except Exception:
                pass
        try:
            self.win.configure(cursor="watch" if busy else "")
        except Exception:
            pass

    def _choose_cache(self):
        cur = self.cache_var.get().strip()
        init = cur if cur and os.path.isdir(cur) else os.path.expanduser("~")
        d = filedialog.askdirectory(title="选择汽水音乐电脑版缓存目录（LunaCacheV2，含 entries.db）",
                                    initialdir=init, mustexist=True)
        if d:
            self.cache_var.set(os.path.abspath(d))

    # ------------------------------------------------------------------ 搜索 / 解析 / 下载
    def _do_search(self):
        if self.busy:
            return
        kw = self.kw_var.get().strip()
        if not kw:
            self._log("请先输入要搜索的歌名或歌手。")
            return
        self._set_busy(True)
        self._log("正在搜索：%s …" % kw)

        def work():
            try:
                res = soda_search(kw)
            except Exception as e:  # 网络错误等
                res = e
            self._ui(lambda: self._search_done(kw, res))

        threading.Thread(target=work, daemon=True).start()

    def _search_done(self, kw, res):
        self._set_busy(False)
        self.lst.delete(0, "end")
        self.hits = []
        if isinstance(res, Exception):
            self._log("搜索失败：%s" % res)
            return
        if not res:
            self._log("没有搜到“%s”相关的曲目。" % kw)
            return
        for h in res:
            flag = "会员" if h["vip"] else ("试听" if h["preview"] else "免费")
            extra = []
            if h.get("artist"):
                extra.append(h["artist"])
            if h.get("duration"):
                extra.append(_fmt_secs(h["duration"]))
            line = "[%s] %s%s" % (flag, h["title"], ("  —  " + "  ".join(extra)) if extra else "")
            self.lst.insert("end", line)
            self.hits.append(h)
        self._log("搜索“%s”找到 %d 条候选：点选一条即可自动解析。" % (kw, len(res)))

    def _on_pick(self, _ev=None):
        if self.busy:
            return
        sel = self.lst.curselection()
        if not sel:
            return
        i = sel[0]
        if i >= len(self.hits):
            return
        h = self.hits[i]
        self.link_var.set(h["id"])
        self._do_parse()

    def _do_parse(self):
        if self.busy:
            return
        link = self.link_var.get().strip()
        if not link:
            self._log("请先粘贴汽水分享链接（如 https://qishui.douyin.com/s/xxxx/）或曲目 ID。")
            return
        self._set_busy(True)
        self.info = None
        try:
            self.btn_get.configure(state="disabled")
        except Exception:
            pass
        self._log("正在解析：%s …" % link)

        def work():
            try:
                res = soda_resolve_track(link)
            except Exception as e:
                res = e
            self._ui(lambda: self._parse_done(res))

        threading.Thread(target=work, daemon=True).start()

    def _parse_done(self, res):
        self._set_busy(False)
        if isinstance(res, Exception):
            self._log("解析失败：%s" % res)
            return
        self.info = res
        try:
            self.btn_get.configure(state="normal")
        except Exception:
            pass
        self._log("—— 解析结果 ——")
        self._log("曲目：%s%s" % (res["name"], ("  -  " + res["artist"]) if res.get("artist") else ""))
        if res.get("album"):
            self._log("专辑：%s" % res["album"])
        prop = "时长：%s" % _fmt_secs(res["duration"])
        if res["vip"]:
            prop += "    属性：会员曲目" + ("（公开接口仅提供 %s 试听）" % _fmt_secs(res["preview_duration"]) if res["preview"] else "")
        elif res["preview"]:
            prop += "    属性：公开接口仅提供 %s 试听" % _fmt_secs(res["preview_duration"])
        else:
            prop += "    属性：公开接口可获取完整音频"
        self._log(prop)
        self._log("可用音质（点“下载所选音质”保存）：")
        seen = set()
        for s_ in sorted(res["streams"], key=lambda x: (_SODA_QUALITY_RANK.get(x["quality"], 0), x["bitrate"]), reverse=True):
            key = (s_["quality"], s_["bitrate"])
            if key in seen:
                continue
            seen.add(key)
            self._log("    %-8s %-4s %4d kbps  %6s  %s" % (
                s_["quality"] or "?", s_["format"], int(s_["bitrate"] / 1000), _fmt_secs(s_["duration"]),
                _fmt_size(s_["size"]) if s_["size"] else ""))
        if res["vip"] or res["preview"]:
            self._log("提示：会员曲目整曲需要登录 Cookie + 官方客户端签名，公开接口拿不到 PlayAuth；"
                      "若你用汽水音乐电脑版播放过，用下面 ② 的“扫描并解密全部缓存”可直接解出整曲。")

    def _do_get(self):
        if self.busy:
            return
        link = self.link_var.get().strip()
        if not link:
            self._log("请先解析一个曲目。")
            return
        quality = self.quality_var.get().split("（")[0].strip() or "best"
        out_dir = self.app.out_dir_var.get().strip() or _default_soda_out_dir()
        try:
            os.makedirs(out_dir, exist_ok=True)
        except OSError as e:
            self._log("无法创建输出目录 %s：%s" % (out_dir, e))
            return
        out_dir = os.path.abspath(out_dir)
        overwrite = bool(self.app.overwrite_var.get())
        tag = bool(self.app.tag_var.get())
        self._set_busy(True)
        self._log("正在下载（音质偏好：%s）→ %s …" % (quality, out_dir))
        t0 = time.time()

        def work():
            try:
                res = soda_get_track(link, out_dir, quality=quality, overwrite=overwrite, tag=tag)
            except Exception as e:
                res = e
            self._ui(lambda: self._get_done(res, out_dir, t0))

        threading.Thread(target=work, daemon=True).start()

    def _get_done(self, res, out_dir, t0):
        self._set_busy(False)
        if isinstance(res, Exception):
            self._log("下载失败：%s" % res)
            return
        info = res["info"]
        self._log("✔ 已保存：%s  （%s，%s，%.2fs%s）" % (
            res["out_path"], res["desc"], _fmt_size(res["size"]), time.time() - t0,
            "，标签已写入" if res.get("tagged") else ""))
        if info["preview"]:
            self._log("提示：这是会员曲目，公开接口只提供 %s 的试听片段；整曲请用下面 ② 扫描电脑版缓存自动解密。" % _fmt_secs(info["preview_duration"]))
        self.app.last_out_dir = out_dir
        try:
            self.app.btn_open_out.configure(state="normal")
            self.app.status_var.set("汽水在线取歌完成：%s" % os.path.basename(res["out_path"]))
        except Exception:
            pass

    # ------------------------------------------------------------------ 缓存解密
    def _do_cache(self):
        if self.busy:
            return
        cache = self.cache_var.get().strip()
        if not cache:
            cache = soda_default_cache_dir()
        if not cache:
            self._log("请先填写汽水音乐电脑版缓存目录（LunaCacheV2，里面应有 entries.db）。")
            return
        out_dir = self.app.out_dir_var.get().strip() or None
        overwrite = bool(self.app.overwrite_var.get())
        self._set_busy(True)
        self._log("正在扫描汽水缓存：%s …" % cache)
        t0 = time.time()

        def on_ev(ev):
            if ev["status"] == "ok":
                line = "[%d/%d] 成功  %s → %s  （%s，%s）" % (
                    ev["index"], ev["total"], ev["name"], os.path.basename(ev["out"]), ev["desc"], _fmt_size(ev["size"]))
            elif ev["status"] == "skip":
                line = "[%d/%d] 跳过  %s：%s" % (ev["index"], ev["total"], ev["name"], ev["msg"])
            else:
                line = "[%d/%d] 失败  %s：%s" % (ev["index"], ev["total"], ev["name"], ev["msg"])
            self._ui(lambda s=line: self._log(s))

        def work():
            try:
                res = soda_decrypt_cache(cache, out_dir, overwrite=overwrite, on_event=on_ev)
            except Exception as e:
                res = e
            self._ui(lambda: self._cache_done(res, t0))

        threading.Thread(target=work, daemon=True).start()

    def _cache_done(self, res, t0):
        self._set_busy(False)
        if isinstance(res, Exception):
            self._log("缓存解密失败：%s" % res)
            return
        self._log("—— 完成：共 %d 条缓存，成功 %d，跳过 %d，失败 %d，用时 %.2fs ——" % (
            res["total"], res["ok"], res["skip"], res["fail"], time.time() - t0))
        self._log("输出目录：%s" % res["out_dir"])
        self.app.last_out_dir = res["out_dir"]
        try:
            self.app.btn_open_out.configure(state="normal")
            self.app.status_var.set("汽水缓存解密：成功 %d / 共 %d 条" % (res["ok"], res["total"]))
        except Exception:
            pass

    # ------------------------------------------------------------------ 关闭
    def _close(self):
        self._closed = True
        try:
            self.win.destroy()
        except Exception:
            pass
        try:
            if getattr(self.app, "_soda_dlg", None) is self:
                self.app._soda_dlg = None
        except Exception:
            pass

def _enable_windows_dpi():
    if os.name != "nt":
        return
    try:
        import ctypes
        try:
            ctypes.windll.shcore.SetProcessDpiAwareness(1)
        except Exception:
            ctypes.windll.user32.SetProcessDPIAware()
    except Exception:
        pass


def gui_main():
    _enable_windows_dpi()
    root = tk.Tk()
    MusicUnlockApp(root)
    root.mainloop()
    return 0


if __name__ == "__main__":
    sys.exit(gui_main())
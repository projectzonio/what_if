"""Minimal FSB5 PCM16 writer: the same layout NightRacer.Audio.Fsb5Bank reads (mode 2, version 1, one 4-byte chunk per sample like the real banks).
Mono or interleaved stereo int16 only. No compression, no encryption, nothing from FMOD: the container is written from the layout the reader documents."""
import struct

RATES = {8000: 1, 11000: 2, 11025: 3, 16000: 4, 22050: 5, 24000: 6, 32000: 7, 44100: 8, 48000: 9}


def write_fsb5(items):
    """items: list of (name, rate, channels, list[int16]) -> bytes."""
    n = len(items)
    names = bytearray()
    offs = []
    for name, _, _, _ in items:
        offs.append(n * 4 + len(names))
        names += name.encode("ascii") + b"\0"
    name_block = b"".join(struct.pack("<I", o) for o in offs) + bytes(names)
    name_block += b"\0" * (-len(name_block) % 4)
    data = bytearray()
    starts = []
    for _, _, _, pcm in items:
        data += b"\0" * (-len(data) % 16)
        starts.append(len(data))
        data += struct.pack("<%dh" % len(pcm), *pcm)
    data += b"\0" * (-len(data) % 16)
    out = bytearray(b"FSB5")
    out += struct.pack("<6I", 1, n, n * 16, len(name_block), len(data), 2)
    out += b"\0" * 32
    for (name, rate, ch, pcm), start in zip(items, starts):
        v = 1 | (RATES[rate] << 1) | ((1 if ch == 2 else 0) << 5) | ((start // 16) << 6) | ((len(pcm) // ch) << 34)
        out += struct.pack("<Q", v) + struct.pack("<I", (4 << 1) | (13 << 25)) + struct.pack("<I", 0)
    out += name_block + data
    return bytes(out)


def read_fsb5(blob):
    """Reads back the names and PCM of a bank written by write_fsb5 or of a real PCM16 FSB5 (tests and the local comparison)."""
    at = blob.find(b"FSB5")
    ver, n, hdr, nb, db, mode = struct.unpack_from("<6I", blob, at + 4)
    if mode != 2:
        raise ValueError("not PCM16")
    t = at + 60
    p = 0
    rows = []
    for _ in range(n):
        v = struct.unpack_from("<Q", blob, t + p)[0]; p += 8
        extra = v & 1
        rate = RATES_INV.get((v >> 1) & 0xF, 0)
        ch = 2 if (v >> 5) & 1 else 1
        off = ((v >> 6) & 0x0FFFFFFF) * 16
        frames = v >> 34
        while extra:
            c = struct.unpack_from("<I", blob, t + p)[0]; p += 4
            extra = c & 1
            size, typ = (c >> 1) & 0xFFFFFF, c >> 25
            if typ == 1 and size >= 1:
                ch = blob[t + p]
            elif typ == 2 and size >= 4:
                rate = struct.unpack_from("<I", blob, t + p)[0]
            p += size
        rows.append([rate, ch, off, frames])
    nt = t + hdr
    ds = nt + nb
    out = []
    for i, (rate, ch, off, frames) in enumerate(rows):
        o = struct.unpack_from("<I", blob, nt + i * 4)[0]
        e = blob.index(b"\0", nt + o)
        pcm = struct.unpack_from("<%dh" % (frames * ch), blob, ds + off)
        out.append((blob[nt + o:e].decode("ascii"), rate, ch, list(pcm)))
    return out


RATES_INV = {v: k for k, v in RATES.items()}

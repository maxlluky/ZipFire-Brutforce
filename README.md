<a href="https://calysoft.net">
    <img src=ZipFire/spider.ico? alt="ZipFire" title="ZipFire" align="right" height="60" />
</a>

# ZipFire-Brutforce
.zip-File Brutforcer written in C#. For demonstration purposes only — not for illegal use.

## Usage
Requires .NET Framework v4.8.

```
.\ZipFire.exe "test.zip" "passList.txt" [--cpu]
```

- Arg 1: path to the `.zip`
- Arg 2: path to the password wordlist (one password per line)
- `--cpu` (optional): skip GPU detection, force CPU-only

As soon as the correct password is found, ZipFire stops and prints it along with the elapsed time.

## GPU offload (since v1.6)
For archives with classic **ZipCrypto** encryption (the default for plain password-protected zips),
ZipFire screens candidates with a fast 12-byte header check instead of fully decrypting the archive
for every attempt. This check runs as a GPU kernel via [ILGPU](https://ilgpu.net/) — **CUDA** on
NVIDIA, **OpenCL** on AMD/Intel — processing millions of passwords per batch. No GPU/driver found,
or `--cpu` passed? It falls back to the same check on CPU, so it always works.

Every GPU "hit" is re-verified with a real decrypt before being reported — a false positive from the
quick check can never produce a wrong result, only a discarded candidate.

**AES-encrypted** archives (WinZip/7-Zip "AES-256") don't support this quick check; those use a
multi-threaded CPU fallback instead (still faster than the old single-threaded loop).

Vulkan was considered but skipped: there's no mature .NET compute library for it, and CUDA + OpenCL
already cover the same GPUs with far less implementation risk.

*Build note:* ILGPU is pulled in via NuGet `PackageReference` — restore before building.

## Performance
| Version | Passwords / minute |
| ------- | ------------------- |
| 1.0.4   | ~250 000 |
| 1.0.5   | ~500 000 – 1 000 000 |
| 1.6 (GPU, ZipCrypto) | Millions — limited by wordlist read speed / GPU, not the cipher check |

## Copyright
© Marschall, 2019. Subject to German copyright law — reproduction, editing, distribution or any use
beyond that law requires the author's written consent. Downloads/copies are for private,
non-commercial use only. Third-party content is credited where used; report any infringement and it
will be removed.

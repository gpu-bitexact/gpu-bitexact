# bitexact-check detulp

- date: 2026-11-30 11:15
- runtime: .NET 10.0.14 X64
- OS: Microsoft Windows 10.0.26100

## det tier: error over all 2^32 inputs (CPU mirror)

| function | inputs counted | 0 ulp | 1 ulp | 2 ulp | > 2 ulp | max ulp (at input) |
|---|---|---|---|---|---|---|
| detRcp(x) | 4227858434 | 2436489218 | 1750390488 | 40978728 | 0 | 2 (0xC0000452) |
| detSqrt(x) | 2130706432 | 1174050484 | 902416026 | 53981350 | 258572 | 3 (0x40436821) |
| detRsqrt(x) | 2130706432 | 1317812706 | 805867197 | 7026529 | 0 | 2 (0x008E4007) |
| detDiv(x, h) | 3171028677 | 1635743970 | 1425471124 | 109342801 | 470782 | 3 (0xE00216B2) |
| detDiv(h, x) | 3171061699 | 1635780101 | 1425452625 | 109358668 | 470305 | 3 (0xD0139BD1) |


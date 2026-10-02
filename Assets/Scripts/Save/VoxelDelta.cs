using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.Save
{
    /// <summary>
    /// 깎인 밀도 지형을 "처음 상태와 다른 표본" 만 모아 기록한다 (B-1, 세이브 v14).
    ///
    /// 전체 2백만 표본을 통째로 저장할 이유가 없다. 처음 상태는 (시드 → <see cref="TerrainGenerator"/>) 로 다시 만들 수 있으므로
    /// 파일에 남길 것은 플레이어가 바꾼 표본뿐이다. 기준은 <see cref="VoxelWorld.PristineDensity"/> — 생성 직후 스냅샷이라
    /// 저장할 때 생성을 다시 돌릴 필요가 없다(광석 덩어리까지 포함한 전체 생성은 수십 ms 라 5분마다 자동 저장에 부담이다).
    ///
    /// 값은 **절대값**(바뀐 뒤의 밀도)이다 — 차이값이 아니다. 그래야 기준이 되는 생성 결과가 조금 달라도 편집한 곳은 정확히 복원된다.
    /// 밀도는 ushort 정수라 저장 전후가 비트까지 같다(부동소수 비교 없음).
    ///
    /// 바이트 배치 (전부 리틀 엔디언):
    ///   [int32] 청크 수
    ///   청크마다 (청크 인덱스 순):
    ///     [byte] cx, [byte] cy, [byte] cz        청크 인덱스 (0~7)
    ///     [uint16] 이 청크에서 바뀐 표본 수
    ///     바뀐 표본마다:
    ///       [uint16] 청크 안 인덱스 (0~4095 = (ly*16+lz)*16+lx)
    ///       [uint16] 밀도 (0~32768)
    /// 표본 하나에 4바이트다. 마지막에 GZip 을 씌운다 (깎인 자리는 0 이 많고 공간적으로 뭉쳐 있어 잘 줄어든다).
    ///
    /// **재질은 저장하지 않는다.** B-1 의 깎기는 밀도만 바꾸고 재질 편집(광맥 치트·SetBlock 으로 채우기)은 호환 층의 테스트 무대일 뿐이다.
    /// 재질 채널은 B-2 에서 설치물과 함께 정해 버전을 올린다.
    /// </summary>
    public static class VoxelDelta
    {
        /// <summary>바뀐 표본 하나가 차지하는 바이트 (압축 전).</summary>
        public const int BytesPerChange = 4;

        /// <summary>청크 하나의 머리말 바이트 (압축 전).</summary>
        public const int BytesPerChunkHeader = 5;

        public struct EncodeResult
        {
            public byte[] Bytes;          // GZip 까지 끝난 것
            public int ChangedSamples;
            public int ChangedChunks;
            public int RawBytes;          // 압축 전
        }

        /// <summary>검증을 마친 델타. <see cref="Apply"/> 가 월드에 얹는다. 해독 단계에서 전부 검사하므로 적용은 실패하지 않는다.</summary>
        public sealed class Decoded
        {
            public readonly List<ChunkChanges> Chunks = new List<ChunkChanges>();
            public int TotalSamples;
        }

        public sealed class ChunkChanges
        {
            public int Cx, Cy, Cz;
            public ushort[] Index;
            public ushort[] Density;
        }

        const int ChunkSamples = Chunk.Size * Chunk.Size * Chunk.Size;   // 4096

        /// <summary>생성 직후 스냅샷과 다른 표본을 모은다. 청크 인덱스 순이라 같은 상태는 항상 같은 바이트다.</summary>
        public static EncodeResult Encode(VoxelWorld world)
        {
            var field = world.Field;
            ushort[] pristine = world.PristineDensity;

            int total = 0;
            int chunkCount = 0;

            byte[] raw;
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(0);   // 청크 수 자리 — 끝나고 채운다

                var changes = new List<(ushort index, ushort density)>(256);
                for (int cy = 0; cy < WorldSettings.ChunksY; cy++)
                for (int cz = 0; cz < WorldSettings.ChunksZ; cz++)
                for (int cx = 0; cx < WorldSettings.ChunksX; cx++)
                {
                    changes.Clear();
                    int i0 = cx * Chunk.Size, j0 = cy * Chunk.Size, k0 = cz * Chunk.Size;
                    for (int ly = 0; ly < Chunk.Size; ly++)
                    for (int lz = 0; lz < Chunk.Size; lz++)
                    {
                        int row = DensityField.Index(i0, j0 + ly, k0 + lz);
                        for (int lx = 0; lx < Chunk.Size; lx++)
                        {
                            ushort actual = field.Density[row + lx];
                            if (actual == pristine[row + lx]) continue;
                            changes.Add((LocalIndex(lx, ly, lz), actual));
                        }
                    }

                    if (changes.Count == 0) continue;
                    chunkCount++;
                    total += changes.Count;

                    writer.Write((byte)cx);
                    writer.Write((byte)cy);
                    writer.Write((byte)cz);
                    writer.Write((ushort)changes.Count);
                    foreach (var (index, density) in changes)
                    {
                        writer.Write(index);
                        writer.Write(density);
                    }
                }

                writer.Flush();
                raw = stream.ToArray();
            }

            // 맨 앞 청크 수를 채운다.
            raw[0] = (byte)chunkCount; raw[1] = (byte)(chunkCount >> 8);
            raw[2] = (byte)(chunkCount >> 16); raw[3] = (byte)(chunkCount >> 24);

            return new EncodeResult
            {
                Bytes = Compress(raw),
                ChangedSamples = total,
                ChangedChunks = chunkCount,
                RawBytes = raw.Length,
            };
        }

        /// <summary>
        /// 델타를 풀어 **전부 검사한다** — 월드를 건드리기 전에 부른다. 하나라도 어긋나면(압축·좌표·인덱스·밀도 범위·남은 바이트)
        /// 예외를 던진다. 불러오기가 그 예외를 받아 Generate 보다 먼저 Corrupt 로 끝내면 월드가 옛 상태 그대로 남는다.
        /// 빈 델타(null / 길이 0)는 "바뀐 것 없음" 이다.
        /// </summary>
        public static Decoded Decode(byte[] compressed)
        {
            var decoded = new Decoded();
            if (compressed == null || compressed.Length == 0) return decoded;

            byte[] raw = Decompress(compressed);
            using (var stream = new MemoryStream(raw))
            using (var reader = new BinaryReader(stream))
            {
                int chunkCount = reader.ReadInt32();
                if (chunkCount < 0 || chunkCount > WorldSettings.TotalChunks)
                    throw new InvalidDataException($"청크 수 {chunkCount} 이 범위(0~{WorldSettings.TotalChunks})를 벗어났다");

                var seen = new HashSet<int>();
                for (int c = 0; c < chunkCount; c++)
                {
                    int cx = reader.ReadByte(), cy = reader.ReadByte(), cz = reader.ReadByte();
                    if (cx >= WorldSettings.ChunksX || cy >= WorldSettings.ChunksY || cz >= WorldSettings.ChunksZ)
                        throw new InvalidDataException($"청크 좌표 ({cx},{cy},{cz}) 가 범위를 벗어났다");
                    if (!seen.Add(VoxelWorld.ChunkIndex(cx, cy, cz)))
                        throw new InvalidDataException($"청크 ({cx},{cy},{cz}) 가 두 번 나온다");

                    int count = reader.ReadUInt16();
                    if (count == 0 || count > ChunkSamples)
                        throw new InvalidDataException($"청크 ({cx},{cy},{cz}) 의 바뀐 표본 수 {count} 이 이상하다");

                    var chunk = new ChunkChanges
                    {
                        Cx = cx, Cy = cy, Cz = cz,
                        Index = new ushort[count],
                        Density = new ushort[count],
                    };
                    for (int i = 0; i < count; i++)
                    {
                        ushort index = reader.ReadUInt16();
                        ushort density = reader.ReadUInt16();
                        if (index >= ChunkSamples)
                            throw new InvalidDataException($"청크 안 인덱스 {index} 가 범위를 벗어났다");
                        if (density > DensityScale.Full)
                            throw new InvalidDataException($"밀도 {density} 가 범위(0~{DensityScale.Full})를 벗어났다");
                        chunk.Index[i] = index;
                        chunk.Density[i] = density;
                    }
                    decoded.Chunks.Add(chunk);
                    decoded.TotalSamples += count;
                }

                if (stream.Position != stream.Length)
                    throw new InvalidDataException($"델타 끝에 남는 바이트가 {stream.Length - stream.Position}개 있다");
            }
            return decoded;
        }

        /// <summary>
        /// 검증된 델타를 갓 생성된 월드의 밀도에 덮어쓴다. 메쉬는 건드리지 않는다 — 호출한 쪽(<see cref="VoxelWorld.Generate"/> 의
        /// 콜백)이 이어서 한 번에 만든다. 적용한 표본 수를 반환한다.
        /// </summary>
        public static int Apply(Decoded decoded, VoxelWorld world)
        {
            if (decoded == null) return 0;

            var field = world.Field;
            int applied = 0;
            foreach (var chunk in decoded.Chunks)
            {
                int i0 = chunk.Cx * Chunk.Size, j0 = chunk.Cy * Chunk.Size, k0 = chunk.Cz * Chunk.Size;
                for (int s = 0; s < chunk.Index.Length; s++)
                {
                    FromLocalIndex(chunk.Index[s], out int lx, out int ly, out int lz);
                    field.Density[DensityField.Index(i0 + lx, j0 + ly, k0 + lz)] = chunk.Density[s];
                    applied++;
                }
            }
            return applied;
        }

        /// <summary>해독과 적용을 한 번에 (월드가 이미 생성된 상태에서). 적용 뒤 전 청크를 Dirty 로 만든다. 테스트·간단한 경로용.</summary>
        public static int Apply(byte[] compressed, VoxelWorld world)
        {
            int applied = Apply(Decode(compressed), world);
            world.MarkAllDirty();
            return applied;
        }

        // Chunk 안 인덱스: x 가 가장 빠르게 — DensityField.Index 와 같은 배치의 로컬판.
        static ushort LocalIndex(int lx, int ly, int lz) => (ushort)((ly * Chunk.Size + lz) * Chunk.Size + lx);

        static void FromLocalIndex(int index, out int lx, out int ly, out int lz)
        {
            lx = index % Chunk.Size;
            lz = index / Chunk.Size % Chunk.Size;
            ly = index / (Chunk.Size * Chunk.Size);
        }

        public static byte[] Compress(byte[] raw)
        {
            using var output = new MemoryStream();
            // UnityEngine 에도 CompressionLevel 이 있어서 이름이 겹친다. 정규화해서 쓴다.
            using (var gzip = new GZipStream(output, System.IO.Compression.CompressionLevel.Optimal))
                gzip.Write(raw, 0, raw.Length);
            return output.ToArray();
        }

        public static byte[] Decompress(byte[] compressed)
        {
            using var input = new MemoryStream(compressed);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            gzip.CopyTo(output);
            return output.ToArray();
        }
    }
}

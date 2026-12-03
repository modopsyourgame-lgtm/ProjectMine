using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.Save
{
    /// <summary>
    /// 깎인 밀도 지형과 바뀐 재질을 "처음 상태와 다른 표본" 만 모아 기록한다 (밀도 B-1 세이브 v14, 재질 구간 B-2 세이브 v15).
    ///
    /// 전체 2백만 표본을 통째로 저장할 이유가 없다. 처음 상태는 (시드 → <see cref="TerrainGenerator"/>) 로 다시 만들 수 있으므로
    /// 파일에 남길 것은 플레이어가 바꾼 표본뿐이다. 기준은 <see cref="VoxelWorld.PristineDensity"/> / <see cref="VoxelWorld.PristineMaterial"/> —
    /// 생성 직후 스냅샷이라 저장할 때 생성을 다시 돌릴 필요가 없다(광석 덩어리까지 포함한 전체 생성은 수십 ms 라 5분마다 자동 저장에 부담이다).
    ///
    /// 값은 **절대값**(바뀐 뒤의 값)이다 — 차이값이 아니다. 그래야 기준이 되는 생성 결과가 조금 달라도 편집한 곳은 정확히 복원된다.
    /// 밀도는 ushort 정수, 재질은 byte 라 저장 전후가 비트까지 같다(부동소수 비교 없음).
    ///
    /// **구간이 둘이다 — 밀도 구간과 재질 구간은 서로 독립이다** (JSON 의 terrainDelta / materialDelta). 한 표본이 밀도만, 재질만, 둘 다 바뀔 수 있고
    /// 각자 자기 구간에만 실린다. 굴착은 밀도만(깎기는 재질을 안 건드린다), 치트 광맥은 재질만, 평탄화의 채움은 둘 다 바꾼다.
    ///
    /// 밀도 구간 바이트 배치 (전부 리틀 엔디언):
    ///   [int32] 청크 수
    ///   청크마다 (청크 인덱스 순):
    ///     [byte] cx, [byte] cy, [byte] cz        청크 인덱스 (0~7)
    ///     [uint16] 이 청크에서 바뀐 표본 수
    ///     바뀐 표본마다:
    ///       [uint16] 청크 안 인덱스 (0~4095 = (ly*16+lz)*16+lx)
    ///       [uint16] 밀도 (0~32768)
    /// 표본 하나에 4바이트다. 마지막에 GZip 을 씌운다 (깎인 자리는 0 이 많고 공간적으로 뭉쳐 있어 잘 줄어든다).
    ///
    /// 재질 구간도 같은 배치인데 표본이 3바이트다 ([uint16] 청크 안 인덱스, [byte] 재질 = <see cref="BlockType"/> 서수). 청크 안 인덱스는
    /// 오름차순이어야 한다(중복·역순은 손상이다 — 인코더가 항상 오름차순으로 쓰므로 같은 상태는 같은 바이트다). 바뀐 재질이 하나도 없으면
    /// 구간 전체가 빈 배열이다 — 안 건드린 세이브는 재질 때문에 커지지 않는다.
    /// </summary>
    public static class VoxelDelta
    {
        /// <summary>바뀐 밀도 표본 하나가 차지하는 바이트 (압축 전).</summary>
        public const int BytesPerChange = 4;

        /// <summary>바뀐 재질 표본 하나가 차지하는 바이트 (압축 전).</summary>
        public const int BytesPerMaterialChange = 3;

        /// <summary>청크 하나의 머리말 바이트 (압축 전).</summary>
        public const int BytesPerChunkHeader = 5;

        public struct EncodeResult
        {
            public byte[] Bytes;          // 밀도 구간, GZip 까지 끝난 것
            public int ChangedSamples;    // 바뀐 밀도 표본 수
            public int ChangedChunks;
            public int RawBytes;          // 압축 전

            // 재질 구간 (v15). 밀도 쪽 수치와 섞지 않는다 — RestoredSamples 등 기존 계약이 밀도 표본 수 기준이다.
            public byte[] MaterialBytes;  // GZip 까지 끝난 것. 바뀐 재질이 없으면 빈 배열
            public int ChangedMaterialSamples;
            public int ChangedMaterialChunks;
            public int MaterialRawBytes;  // 압축 전
        }

        /// <summary>검증을 마친 델타. <see cref="Apply(Decoded, VoxelWorld)"/> 가 월드에 얹는다. 해독 단계에서 전부 검사하므로 적용은 실패하지 않는다.</summary>
        public sealed class Decoded
        {
            public readonly List<ChunkChanges> Chunks = new List<ChunkChanges>();
            public int TotalSamples;

            public readonly List<ChunkMaterialChanges> MaterialChunks = new List<ChunkMaterialChanges>();
            public int TotalMaterialSamples;
        }

        public sealed class ChunkChanges
        {
            public int Cx, Cy, Cz;
            public ushort[] Index;
            public ushort[] Density;
        }

        public sealed class ChunkMaterialChanges
        {
            public int Cx, Cy, Cz;
            public ushort[] Index;
            public byte[] Material;
        }

        const int ChunkSamples = Chunk.Size * Chunk.Size * Chunk.Size;   // 4096

        /// <summary>
        /// 재질 값의 상한 — <see cref="BlockType"/> 의 가장 큰 서수. 열거형에서 읽어 새 재질이 늘어도 따라간다.
        /// 이보다 큰 값은 손상이다: 이후 BlockDatabase 조회·깎기 판정이 그 서수를 인덱스로 쓴다.
        /// </summary>
        public static readonly byte MaxMaterial = ComputeMaxMaterial();

        static byte ComputeMaxMaterial()
        {
            int max = 0;
            foreach (BlockType t in Enum.GetValues(typeof(BlockType)))
                if ((int)t > max) max = (int)t;
            return (byte)max;
        }

        /// <summary>
        /// 생성 직후 스냅샷과 다른 표본을 모은다 (밀도·재질 한 번에). 청크 인덱스 순이라 같은 상태는 항상 같은 바이트다.
        /// </summary>
        public static EncodeResult Encode(VoxelWorld world)
        {
            var field = world.Field;
            ushort[] pristineDensity = world.PristineDensity;
            byte[] pristineMaterial = world.PristineMaterial;

            int densityTotal = 0, densityChunks = 0;
            int materialTotal = 0, materialChunks = 0;

            // 표본 2백만 x 2 채널을 하나씩 비교하면(밀도만이던 옛 Encode 가 4~8ms) 재질을 더한 뒤엔 자동 저장·ESC 저장이 한 프레임을 넘긴다.
            // 그래서 먼저 두 배열을 ulong 단위(밀도 4표본·재질 8표본씩)로 한 번 훑어 **다른 행**(j,k 한 줄 = x 방향 SX 표본)만 표시하고,
            // 아래 청크 루프는 표시된 행만 표본 단위로 훑는다. 실측(Unity 6 Mono, 밀도 2M + 재질 2M 비교): 표본마다 4.3ms, Span.SequenceEqual 10ms(Mono 에서
            // 벡터화가 안 돼 오히려 느리다), ulong 캐스트 루프 1.6ms.
            int rowCount = DensityField.SY * DensityField.SZ;
            var rowDensityChanged = new bool[rowCount];
            var rowMaterialChanged = new bool[rowCount];
            const int densityPerWord = sizeof(ulong) / sizeof(ushort);   // 4
            const int materialPerWord = sizeof(ulong) / sizeof(byte);    // 8
            if (field.Density.Length % densityPerWord == 0 && field.Material.Length % materialPerWord == 0
                && DensityField.SX % materialPerWord == 0)   // 한 단어가 두 행에 걸치지 않는다
            {
                var density64 = MemoryMarshal.Cast<ushort, ulong>(new ReadOnlySpan<ushort>(field.Density));
                var pristineDensity64 = MemoryMarshal.Cast<ushort, ulong>(new ReadOnlySpan<ushort>(pristineDensity));
                for (int u = 0; u < density64.Length; u++)
                    if (density64[u] != pristineDensity64[u]) rowDensityChanged[u * densityPerWord / DensityField.SX] = true;

                var material64 = MemoryMarshal.Cast<byte, ulong>(new ReadOnlySpan<byte>(field.Material));
                var pristineMaterial64 = MemoryMarshal.Cast<byte, ulong>(new ReadOnlySpan<byte>(pristineMaterial));
                for (int u = 0; u < material64.Length; u++)
                    if (material64[u] != pristineMaterial64[u]) rowMaterialChanged[u * materialPerWord / DensityField.SX] = true;
            }
            else
            {
                // 표본 수가 ulong 으로 안 나뉘면(지금은 2^21 이라 없는 일) 전부 훑는다.
                for (int r = 0; r < rowCount; r++) { rowDensityChanged[r] = true; rowMaterialChanged[r] = true; }
            }

            byte[] densityRaw, materialRaw;
            using (var densityStream = new MemoryStream())
            using (var densityWriter = new BinaryWriter(densityStream))
            using (var materialStream = new MemoryStream())
            using (var materialWriter = new BinaryWriter(materialStream))
            {
                densityWriter.Write(0);    // 청크 수 자리 — 끝나고 채운다
                materialWriter.Write(0);

                var densityChanges = new List<(ushort index, ushort density)>(256);
                var materialChanges = new List<(ushort index, byte material)>(256);
                for (int cy = 0; cy < WorldSettings.ChunksY; cy++)
                for (int cz = 0; cz < WorldSettings.ChunksZ; cz++)
                for (int cx = 0; cx < WorldSettings.ChunksX; cx++)
                {
                    densityChanges.Clear();
                    materialChanges.Clear();
                    int i0 = cx * Chunk.Size, j0 = cy * Chunk.Size, k0 = cz * Chunk.Size;
                    for (int ly = 0; ly < Chunk.Size; ly++)
                    for (int lz = 0; lz < Chunk.Size; lz++)
                    {
                        int rowIndex = (j0 + ly) * DensityField.SZ + (k0 + lz);
                        bool densityRow = rowDensityChanged[rowIndex], materialRow = rowMaterialChanged[rowIndex];
                        if (!densityRow && !materialRow) continue;

                        int row = DensityField.Index(i0, j0 + ly, k0 + lz);
                        for (int lx = 0; lx < Chunk.Size; lx++)
                        {
                            int n = row + lx;
                            if (densityRow)
                            {
                                ushort actualDensity = field.Density[n];
                                if (actualDensity != pristineDensity[n])
                                    densityChanges.Add((LocalIndex(lx, ly, lz), actualDensity));
                            }
                            if (materialRow)
                            {
                                byte actualMaterial = field.Material[n];
                                if (actualMaterial != pristineMaterial[n])
                                    materialChanges.Add((LocalIndex(lx, ly, lz), actualMaterial));
                            }
                        }
                    }

                    if (densityChanges.Count > 0)
                    {
                        densityChunks++;
                        densityTotal += densityChanges.Count;

                        densityWriter.Write((byte)cx);
                        densityWriter.Write((byte)cy);
                        densityWriter.Write((byte)cz);
                        densityWriter.Write((ushort)densityChanges.Count);
                        foreach (var (index, density) in densityChanges)
                        {
                            densityWriter.Write(index);
                            densityWriter.Write(density);
                        }
                    }

                    if (materialChanges.Count > 0)
                    {
                        materialChunks++;
                        materialTotal += materialChanges.Count;

                        materialWriter.Write((byte)cx);
                        materialWriter.Write((byte)cy);
                        materialWriter.Write((byte)cz);
                        materialWriter.Write((ushort)materialChanges.Count);
                        foreach (var (index, material) in materialChanges)
                        {
                            materialWriter.Write(index);
                            materialWriter.Write(material);
                        }
                    }
                }

                densityWriter.Flush();
                materialWriter.Flush();
                densityRaw = densityStream.ToArray();
                materialRaw = materialStream.ToArray();
            }

            // 맨 앞 청크 수를 채운다.
            PatchChunkCount(densityRaw, densityChunks);

            byte[] materialBytes = Array.Empty<byte>();
            if (materialChunks > 0)
            {
                PatchChunkCount(materialRaw, materialChunks);
                materialBytes = Compress(materialRaw);
            }

            return new EncodeResult
            {
                Bytes = Compress(densityRaw),
                ChangedSamples = densityTotal,
                ChangedChunks = densityChunks,
                RawBytes = densityRaw.Length,
                MaterialBytes = materialBytes,
                ChangedMaterialSamples = materialTotal,
                ChangedMaterialChunks = materialChunks,
                MaterialRawBytes = materialChunks > 0 ? materialRaw.Length : 0,
            };
        }

        static void PatchChunkCount(byte[] raw, int chunkCount)
        {
            raw[0] = (byte)chunkCount; raw[1] = (byte)(chunkCount >> 8);
            raw[2] = (byte)(chunkCount >> 16); raw[3] = (byte)(chunkCount >> 24);
        }

        /// <summary>밀도 구간만 해독한다 (재질 변화 없음). 옛 호출·밀도 형식 테스트용.</summary>
        public static Decoded Decode(byte[] compressed) => Decode(compressed, null);

        /// <summary>
        /// 델타를 풀어 **전부 검사한다** — 월드를 건드리기 전에 부른다. 밀도 구간과 재질 구간 둘 다 하나라도 어긋나면
        /// (압축·좌표·인덱스·밀도/재질 범위·남은 바이트) 예외를 던진다. 불러오기가 그 예외를 받아 Generate 보다 먼저 Corrupt 로 끝내면
        /// 월드가 옛 상태 그대로 남는다. 재질 구간의 예외 메시지는 "재질 구간:" 으로 시작한다.
        /// 빈 구간(null / 길이 0)은 "바뀐 것 없음" 이다.
        /// </summary>
        public static Decoded Decode(byte[] compressedDensity, byte[] compressedMaterial)
        {
            var decoded = new Decoded();
            DecodeDensity(compressedDensity, decoded);
            DecodeMaterial(compressedMaterial, decoded);
            return decoded;
        }

        static void DecodeDensity(byte[] compressed, Decoded decoded)
        {
            if (compressed == null || compressed.Length == 0) return;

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
        }

        static void DecodeMaterial(byte[] compressed, Decoded decoded)
        {
            if (compressed == null || compressed.Length == 0) return;

            try
            {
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

                        var chunk = new ChunkMaterialChanges
                        {
                            Cx = cx, Cy = cy, Cz = cz,
                            Index = new ushort[count],
                            Material = new byte[count],
                        };
                        int previous = -1;
                        for (int i = 0; i < count; i++)
                        {
                            ushort index = reader.ReadUInt16();
                            byte material = reader.ReadByte();
                            if (index >= ChunkSamples)
                                throw new InvalidDataException($"청크 안 인덱스 {index} 가 범위를 벗어났다");
                            if (index <= previous)
                                throw new InvalidDataException($"청크 ({cx},{cy},{cz}) 의 인덱스 {index} 가 중복이거나 오름차순이 아니다");
                            if (material > MaxMaterial)
                                throw new InvalidDataException($"재질 {material} 이 범위(0~{MaxMaterial})를 벗어났다");
                            previous = index;
                            chunk.Index[i] = index;
                            chunk.Material[i] = material;
                        }
                        decoded.MaterialChunks.Add(chunk);
                        decoded.TotalMaterialSamples += count;
                    }

                    if (stream.Position != stream.Length)
                        throw new InvalidDataException($"끝에 남는 바이트가 {stream.Length - stream.Position}개 있다");
                }
            }
            catch (Exception e)
            {
                // 압축 해제 실패·잘린 데이터(EndOfStreamException) 포함 전부 같은 손상으로 보고한다 — 어느 구간인지 메시지에서 보이게.
                throw new InvalidDataException("재질 구간: " + e.Message, e);
            }
        }

        /// <summary>
        /// 검증된 델타를 갓 생성된 월드의 밀도·재질에 덮어쓴다. 메쉬는 건드리지 않는다 — 호출한 쪽(<see cref="VoxelWorld.Generate"/> 의
        /// 콜백)이 이어서 한 번에 만든다. 밀도와 재질을 같은 호출에서 끝낸다(반쯤 적용된 채 돌아가지 않는다).
        /// 적용한 **밀도** 표본 수를 반환한다 (재질 표본 수는 <see cref="Decoded.TotalMaterialSamples"/>).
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

            foreach (var chunk in decoded.MaterialChunks)
            {
                int i0 = chunk.Cx * Chunk.Size, j0 = chunk.Cy * Chunk.Size, k0 = chunk.Cz * Chunk.Size;
                for (int s = 0; s < chunk.Index.Length; s++)
                {
                    FromLocalIndex(chunk.Index[s], out int lx, out int ly, out int lz);
                    field.Material[DensityField.Index(i0 + lx, j0 + ly, k0 + lz)] = chunk.Material[s];
                }
            }
            return applied;
        }

        /// <summary>해독과 적용을 한 번에 (월드가 이미 생성된 상태에서). 적용 뒤 전 청크를 Dirty 로 만든다. 테스트·간단한 경로용.</summary>
        public static int Apply(byte[] compressed, VoxelWorld world, byte[] compressedMaterial = null)
        {
            int applied = Apply(Decode(compressed, compressedMaterial), world);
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

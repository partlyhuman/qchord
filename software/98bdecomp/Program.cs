using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using _98bdecomp;
using static _98bdecomp.Constants;

Debug.Assert(args.Length > 2, "Usage: 98bdecomp [base.98b] [donor.98b] [output.98b]");

// we'll modify the base bank
Soundbank98 bank = new(File.ReadAllBytes(args[0]));
Soundbank98 donorBank = new(File.ReadAllBytes(args[1]));

void RelocateDonorPointers(Soundbank98 bank, Soundbank98 donorBank)
{
    var donorRelocs = donorBank[RLOC].AsSpanOf<RelocEntry>();

    // We're going to be concatenating donor PARA after base PARA so all donor PARA-space addresses shift up this much, e.g. 0 -> new start
    UInt16 paraAddressInWordsShift = (UInt16)bank[PARA].AsSpanOf<UInt16>().Length;
    // TODO verify 

    // We're going to be concatenating donor SAMP after base SAMP, and also assuming that the donor samples fit in the remaining size of that page (limitation)
    // So donor's first page is the same as the original last page
    var baseSampleLenWords = bank[SAMP].AsSpanOf<UInt16>().Length;
    var samplePageShift = baseSampleLenWords / SamplePageSizeInWords;
    // And the offset we apply to any donor sample is the end of samples in the last base page
    var sampleAddressShift = baseSampleLenWords - (samplePageShift * SamplePageSizeInWords);
    // Now let's verify the donor samples fit in the remainder of the last page
    var donorSampleLenWords = donorBank[SAMP].AsSpanOf<UInt16>().Length;
    Debug.Assert(sampleAddressShift + donorSampleLenWords <= SamplePageSizeInWords,
        "Donor samples don't fit in remaining page size, this is a limitation");

    Console.WriteLine($"Remapping {donorRelocs.Length} relocs from donor bank.");
    Console.WriteLine(
        $"Relocating paraAddressShift={paraAddressInWordsShift} samplePageShift={samplePageShift} sampleAddressShift={sampleAddressShift}");

    for (var i = 0; i < donorRelocs.Length; i++)
    {
        var reloc = donorRelocs[i];
        Span<byte> data = donorBank.Data[reloc.Pointer..];
        Console.WriteLine($"Reloc {i} pointer {reloc.Pointer} byte here={data[0]:x02} {data[1]:x02}");

        // Modify the pointer this reloc entry is referring to
        switch (reloc.Type)
        {
            case RelocEntry.PointerType.Param:
            {
                // TODO check page boundary after moving
                MemoryMarshal.AsRef<UInt16>(data) += paraAddressInWordsShift;
                Console.WriteLine($"After byte here={data[0]:x02} {data[1]:x02}");

                break;
            }
            case RelocEntry.PointerType.MA2Page:
            {
                // MA2 frequency object, 3 words
                var ma2 = MemoryMarshal.Cast<byte, UInt16>(data)[..3];
                // Could assert TYP bit here is 0 for MA2 frequency object
                // sample page number = upper 10 bits of word 3 of MA2
                // NOTE we only support the existing number being 0 anyway, we don't support added samples crossing a page boundary
                var value = ma2[2] >> 6;
                Debug.Assert(value == 0, "Only support page 0 in donor");
                value += samplePageShift;
                ma2[2] = (UInt16)((ma2[2] & 0b111111) | (value << 6));
                break;
            }
            case RelocEntry.PointerType.MA2Loop:
            {
                // MA2 Xfer object, 2 words
                var xfer = MemoryMarshal.Cast<byte, UInt16>(data)[..2];
                // See packing table in prosound.doc
                Int32 value = xfer[1] >> 4 | xfer[0] << 12;
                value += sampleAddressShift * 1024; // uses subsample indexing
                xfer[0] = (UInt16)(value >> 12);
                xfer[1] = (UInt16)((xfer[1] & 0b1111) | (value << 4));
                break;
            }
            case RelocEntry.PointerType.MBEnd:
            {
                // MB object, 2 words
                var mb = MemoryMarshal.Cast<byte, UInt16>(data)[..2];
                // See packing table in prosound.doc
                Int32 value = mb[0] | (mb[1] << 16);
                value += sampleAddressShift * 0x4000;
                mb[0] = (UInt16)(value & 0xFFFF);
                mb[1] = (UInt16)(value >> 16);
                break;
            }
            default:
                throw new ArgumentOutOfRangeException();
        }

        // After we concatenate, these pointers have to point to the same spot in the merged PARA table.
        // Right now, this pointer is ABSOLUTE into DONOR, and we need it to be ABSOLUTE into CONCATENATED;
        // One way to do this is subtract off start of PARA in donor (so it's para-relative) and then add the start of the donor PARAs in the post-concatenated file
        reloc.Pointer = reloc.Pointer
                        - donorBank[PARA].OriginalFilePositionAbsoluteBytes
                        + bank[PARA].OriginalFilePositionAbsoluteBytes
                        + bank[PARA].Data.Length; // Since the donors are concatenated right after the original
        donorRelocs[i] = reloc;
    }
}

RelocateDonorPointers(bank, donorBank);
bank[PARA] = new RiffChunk(bank[PARA], donorBank[PARA]);
bank[RLOC] = new RiffChunk(bank[RLOC], donorBank[RLOC]);
bank[SAMP] = new RiffChunk(bank[SAMP], donorBank[SAMP]);
bank.Update();

using var outStream = File.OpenWrite(args[2]);
outStream.Write(bank.Data);
Console.Write($"Done. Wrote {outStream.Position} bytes to {args[2]}");
outStream.Close();

/*
for (int offset = 0; offset < bytes.Length;)
{
    RiffChunk chunk = new RiffChunk(ref bytes, ref offset);
    Console.WriteLine($"> Chunk {chunk.Id} length {chunk.Data.Length}");
    switch (chunk.Id)
    {
        case "PRIO":
        {
            PriorityData prio = new PriorityData(chunk.Data);
            // PriorityData prio = chunk.ReadStructAtWord<PriorityData>(0);
            Console.WriteLine($"Soundbank {prio.Name} priority {prio.Priority}");
            break;
        }

        case "IMAP":
        {
            ReadOnlySpan<byte> marker = [0xff, 0xff];
            int split1 = chunk.Data.IndexOf(marker);
            int split2 = chunk.Data.LastIndexOf(marker);

            Span<byte> instrumentTableSpan = chunk.Data[..split1].Trim(marker);
            Span<byte> drumsetTableSpan = chunk.Data[split1..split2].Trim(marker);

            var instrumentTable = MemoryMarshal.Cast<byte, InstrumentTableData>(instrumentTableSpan);
            var drumsetTable = MemoryMarshal.Cast<byte, InstrumentTableData>(drumsetTableSpan);

            Console.WriteLine(
                $"Instrument table found at {offset + split1:x8} + {instrumentTableSpan.Length:x8} with {instrumentTable.Length} instruments");
            foreach (var instrument in instrumentTable)
            {
                Console.WriteLine(instrument);
            }

            Console.WriteLine($"Drumset table found at {offset + split2 + 2:x8} + {drumsetTableSpan.Length:x8} with {drumsetTable.Length} drumsets");
            break;
        }

        case "PARA":
        {
            // Easier to parse this as a stream where we can consume variable sizes
            using Stream chunkStream = new MemoryStream(bytes, offset - chunk.Data.Length, chunk.Data.Length);
            using BinaryReader reader = new BinaryReader(chunkStream);

            // 1. grab split definitions until the last one
            InstrumentSplitDefinition[] splits = InstrumentSplitDefinition.ReadAllSplits(reader).ToArray();

            for (int si = 0; si < splits.Length; si++)
            {
                InstrumentSplitDefinition splitDefinition = splits[si];
                // Sound pointer points to the PtrTab, the struct begins one word earlier
                reader.BaseStream.Seek((splitDefinition.SoundPointer - 1) * sizeof(UInt16), SeekOrigin.Begin);
                Console.WriteLine($"---Sound {si} at 0x{chunkStream.Position / 2:x04} in chunk");
                Sound sound = reader.ReadStruct<Sound>();
                Console.WriteLine(sound);

                Console.WriteLine($"{sound.CountKeyboardTables()} Kbd pointers:");
                for (int i = 0; i < sound.CountKeyboardTables(); i++)
                {
                    var ptr = reader.ReadUInt16();
                    Console.WriteLine($"{ptr:x04}");
                }

                Console.WriteLine($"{sound.CountEnvelopes()} Eg pointers:");
                for (int i = 0; i < sound.CountEnvelopes(); i++)
                {
                    var ptr = reader.ReadUInt16();
                    Console.WriteLine($"{ptr:x04}");
                }

                Console.WriteLine($"{sound.CountModulators()} Mod pointers:");
                for (int i = 0; i < sound.CountModulators(); i++)
                {
                    var ptr = reader.ReadUInt16();
                    Console.WriteLine($"{ptr:x04}");
                }

                // Should be at the object count object
                ObjectCounts oc = reader.ReadStruct<ObjectCounts>();
                Console.WriteLine(oc);

                // Ma1 objects definition
                for (int i = 0; i < oc.CountMA1(); i++)
                {
                    MA1 ma1 = reader.ReadStruct<MA1>();
                    Console.WriteLine(ma1);
                }

                // Ma2 objects definition
                for (int i = 0; i < oc.CountMA2(); i++)
                {
                    MA2 ma2 = MA2.ReadDynamic(reader);
                    Console.WriteLine(ma2);
                }

                // Mb objects definition
                for (int i = 0; i < oc.CountMB(); i++)
                {
                    MB mb = reader.ReadStruct<MB>();
                    Console.WriteLine(mb);
                }

                // Mx objects definition
                for (int i = 0; i < oc.CountMX(); i++)
                {
                    MX mx = reader.ReadStruct<MX>();
                    Console.WriteLine(mx);
                }

                // My objects definition
                for (int i = 0; i < oc.CountMY(); i++)
                {
                    MY my = MY.ReadDynamic(reader);
                    Console.WriteLine(my);
                }

                // Modulator definitions
                for (int i = 0; i < sound.CountModulators(); i++)
                {
                    var modulator = reader.ReadStruct<Modulator>();
                    Console.WriteLine(modulator);
                }

                // Enveloppe generator definitions
                for (int i = 0; i < sound.CountEnvelopes(); i++)
                {
                    var envelope = Envelope.ReadDynamic(reader);
                    Console.WriteLine(envelope);
                }

                // how far are we?
                // Span<byte> streamUntilHere = chunk.Data[..(int)chunkStream.Position];
                // // Dump the instrument splits to disk to compare to 94I, should appear as MINS block
                // string dumpPath = Path.Combine(Path.GetDirectoryName(inputPath), "temp.MINS.bin");
                // File.WriteAllBytes(dumpPath, streamUntilHere.ToArray());
                // Console.WriteLine($"Dumped to {dumpPath}");

                Console.WriteLine($"pointer = chunk words {chunkStream.Position / 2:x04} vs ptrtab pointer = {sound.PtrtabPointer:x04}");

                // Keyboard table definitions
                if (sound.CountKeyboardTables() is var keyboardTableCount and > 0)
                {
                    Console.WriteLine($"{keyboardTableCount} keyboard tables... not implemented/needed");
                }

                // Ptrtab table definitions
                Console.Write($"Pointer table @{sound.PtrtabPointer:x04}: ");
                PtrTab ptrtab = chunk.ReadStructAtWord<PtrTab>(sound.PtrtabPointer);
                Console.WriteLine(ptrtab);
            }

            break;
        }
        case "RLOC":
        {
            var relocs = MemoryMarshal.Cast<byte, RelocEntry>(chunk.Data);
            Console.WriteLine("Reloc table: ");
            foreach (var grouping in relocs.ToArray().GroupBy(r => r.Type))
            {
                Console.WriteLine($" {grouping.Count()} entries of type {grouping.Key}");
            }

            break;
        }
        case "SAMP":
        {
            Console.WriteLine("Sample table");
            Console.WriteLine("TBD");
            break;
        }
        default:
            throw new ArgumentOutOfRangeException($"Unexpected chunk {chunk.Id}");
            break;
    }
}
*/

// Game plan:
// It's actually NOT THAT BAD, because of the RELOC TABLE!!! AHHHH!!!
// 0. plan to simply append:
//    new PARA = base PARA + donor PARA 
//    new SAMP = base SAMP + donor SAMP
// 1. go over donor RELOC, dereference the pointers, and add how much they're shifting up, like base PARA or base SAMP or page-based, depending on the type of pointer
// 2. shift the donor RELOC entries themselves (by base PARA, the pointers all live in PARA space)
//    in other words, RELOC is Reloc entries, with pointers to pointers in PARA, which point to various different things based on the reloc entry type.
//    the reloc entry pointers shift up base PARA because they all are in PARA space and we simply concatenated base PARA + donor PARA
// 3. base PARA + donor modified PARA = new PARA
//    base SAMP + donor SAMP = new SAMP
//    base RELOC + donor modified RELOC = new RELOC
// 4. Hack the base IMAP instrument table, for the replaced base programs, substitute the new PARA pointer (from donor instrument table),
//    remembering to shift up base PARA
// 5. profit???????
// Not included: samples or para crossing borders. may be able to get away without handling this while doing omnichord replacements because they're so small, we may luck out
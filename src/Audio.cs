using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ShiDian {
    // One bounded waveIn buffer, retained until reset. No recording files on disk.
    internal sealed class Microphone : IDisposable {
        public const int Seconds=119, BytesPerSecond=32000;
        const int Capacity=Seconds*BytesPerSecond;
        [StructLayout(LayoutKind.Sequential,Pack=2)]
        struct Format {
            internal ushort tag,channels;
            internal uint rate,bytes;
            internal ushort align,bits,extra;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Header {
            internal IntPtr data;
            internal uint size,recorded;
            internal IntPtr user;
            internal uint flags,loops;
            internal IntPtr next,reserved;
        }
        [DllImport("winmm.dll")] static extern uint waveInOpen(out IntPtr h,uint id,ref Format format,IntPtr cb,IntPtr user,uint flags);
        [DllImport("winmm.dll")] static extern uint waveInPrepareHeader(IntPtr h,IntPtr p,int size);
        [DllImport("winmm.dll")] static extern uint waveInAddBuffer(IntPtr h,IntPtr p,int size);
        [DllImport("winmm.dll")] static extern uint waveInStart(IntPtr h);
        [DllImport("winmm.dll")] static extern uint waveInStop(IntPtr h);
        [DllImport("winmm.dll")] static extern uint waveInReset(IntPtr h);
        [DllImport("winmm.dll")] static extern uint waveInUnprepareHeader(IntPtr h,IntPtr p,int size);
        [DllImport("winmm.dll")] static extern uint waveInClose(IntPtr h);
        IntPtr device,buffer,header;
        readonly int size=Marshal.SizeOf(typeof(Header));
        bool prepared;
        static void Check(uint code) {if(code!=0) throw new InvalidOperationException();}
        public Microphone() {
            var format=new Format {tag=1,channels=1,rate=16000,bytes=BytesPerSecond,align=2,bits=16};
            try {
                Check(waveInOpen(out device,uint.MaxValue,ref format,IntPtr.Zero,IntPtr.Zero,0));
                header=Marshal.AllocHGlobal(size);
                buffer=Marshal.AllocHGlobal(Capacity);
                Marshal.StructureToPtr(new Header {data=buffer,size=Capacity},header,false);
                Check(waveInPrepareHeader(device,header,size));prepared=true;
                Check(waveInAddBuffer(device,header,size));
                Check(waveInStart(device));
            } catch {Dispose();throw;}
        }
        public byte[] Finish() {
            Check(waveInStop(device));Check(waveInReset(device));
            var info=(Header)Marshal.PtrToStructure(header,typeof(Header));
            if(info.recorded>Capacity || info.recorded<8000) throw new FormatException("录音过短，请重新录制。");
            var pcm=new byte[info.recorded];
            Marshal.Copy(buffer,pcm,0,pcm.Length);
            return Wave(pcm);
        }
        internal static byte[] Wave(byte[] pcm) {
            if(pcm.Length>Capacity || pcm.Length%2!=0 || pcm.Length<8000) throw new FormatException("录音长度无效。");
            using(var stream=new MemoryStream())
            using(var writer=new BinaryWriter(stream)) {
                writer.Write(Encoding.ASCII.GetBytes("RIFF"));writer.Write(36+pcm.Length);
                writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));writer.Write(16);
                writer.Write((short)1);writer.Write((short)1);writer.Write(16000);
                writer.Write(BytesPerSecond);writer.Write((short)2);writer.Write((short)16);
                writer.Write(Encoding.ASCII.GetBytes("data"));writer.Write(pcm.Length);writer.Write(pcm);
                return stream.ToArray();
            }
        }
        public void Dispose() {
            if(device!=IntPtr.Zero) {
                waveInReset(device);
                if(prepared && waveInUnprepareHeader(device,header,size)!=0) return;
                waveInClose(device); device=IntPtr.Zero;
            }
            if(header!=IntPtr.Zero) {Marshal.FreeHGlobal(header);header=IntPtr.Zero;}
            if(buffer!=IntPtr.Zero) {Marshal.FreeHGlobal(buffer);buffer=IntPtr.Zero;}
        }
    }
}

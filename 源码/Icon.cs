#if MAKEICON
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Collections.Generic;
namespace InputDeck {
    internal class MakeIcon {
        public static void Main(string[] args){
            var data=new List<byte[]>();
            int[] sizes={16,24,32,48,64,128,256};
            foreach(int size in sizes)using(var bmp=new Bitmap(size,size,PixelFormat.Format32bppArgb))
            using(var g=Graphics.FromImage(bmp))using(var stream=new MemoryStream()) {
                Ink.Setup(g);g.Clear(Color.Transparent);Ink.Mark(g,0,0,size);
                bmp.Save(stream,ImageFormat.Png);data.Add(stream.ToArray());
            }
            using(var f=new BinaryWriter(File.Create(args[0]))) {
                f.Write((short)0);f.Write((short)1);f.Write((short)data.Count);
                int offset=6+16*data.Count;
                for(int i=0;i<data.Count;i++){
                    f.Write((byte)sizes[i]);f.Write((byte)sizes[i]);f.Write((short)0);
                    f.Write((short)1);f.Write((short)32);f.Write(data[i].Length);f.Write(offset);offset+=data[i].Length;
                }
                foreach(var a in data)f.Write(a);
            }
        }
    }
}
#endif

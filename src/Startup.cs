using System;
using System.IO;
using Microsoft.Win32;

namespace ShiDian {
    sealed class Startup {
        const string Name="ShiDianTodo";
        const string Suffix="\" --startup";
        readonly string path, command;

        public Startup(string exe,string registryPath=@"Software\Microsoft\Windows\CurrentVersion\Run") {
            path=registryPath;
            command="\""+exe+Suffix;
        }

        string Read() {
            using(var key=Registry.CurrentUser.OpenSubKey(path)) {
                if(key==null) return null;
                var value=key.GetValue(Name,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
                if(value==null) return null;
                var text=value as string;
                if(text==null || !text.StartsWith("\"") || !text.EndsWith(Suffix,StringComparison.Ordinal)
                    || text.Length<=Suffix.Length+1 || text.IndexOf('"',1)!=text.Length-Suffix.Length)
                    throw new IOException("启动项名称已被其他命令占用。");
                return text;
            }
        }

        public bool Registered { get { return Read()!=null; } }

        public void Repair() {
            var old=Read();
            if(old==null || String.Equals(old,command,StringComparison.OrdinalIgnoreCase)) return;
            var previous=old.Substring(1,old.Length-1-Suffix.Length);
            if(!File.Exists(previous)) Set(true);
        }

        public void Set(bool enabled) {
            Read();
            if(enabled && command.Length>260) throw new IOException("文件路径过长，请将程序移到较短的路径。");
            using(var key=Registry.CurrentUser.CreateSubKey(path)) {
                if(enabled) key.SetValue(Name,command,RegistryValueKind.String);
                else key.DeleteValue(Name,false);
            }
            if(Read()!=(enabled?command:null)) throw new IOException("启动项未能保存。");
        }
    }
}

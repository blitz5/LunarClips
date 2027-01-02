using System;
using System.IO;
using System.Management;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Sovereign
{
    static class Auth
    {
        const string DefaultServer = "https://sovereign-auth.onrender.com";
        static string server;
        public static string Server { get { return server ?? DefaultServer; } set { server = value; } }

        static string tokenFile { get { return Path.Combine(Paths.Local, "auth.token"); } }

        public static string Username { get; private set; }
        public static bool LoggedIn { get; private set; }

        public static string GetHwid()
        {
            string raw = "";
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT SerialNumber FROM Win32_BaseBoard"))
                    foreach (var o in s.Get()) { raw += o["SerialNumber"]; break; }
                using (var s = new ManagementObjectSearcher("SELECT ProcessorId FROM Win32_Processor"))
                    foreach (var o in s.Get()) { raw += o["ProcessorId"]; break; }
                using (var s = new ManagementObjectSearcher("SELECT SerialNumber FROM Win32_BIOS"))
                    foreach (var o in s.Get()) { raw += o["SerialNumber"]; break; }
            }
            catch { }
            if (raw.Length == 0) raw = Environment.MachineName + Environment.UserName;
            using (var sha = SHA256.Create())
            {
                var h = sha.ComputeHash(Encoding.UTF8.GetBytes(raw));
                var sb = new StringBuilder(64);
                foreach (byte b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        public static LoginResult Login(string username, string password)
        {
            try
            {
                string hwid = GetHwid();
                string json = Post(Server + "/auth/login", "{\"username\":" + JsonString(username) + ",\"password\":" + JsonString(password) + ",\"hwid\":" + JsonString(hwid) + "}");
                var d = SimpleJson.Parse(json);
                string token = d.ContainsKey("token") ? d["token"] as string : null;
                if (token == null) return new LoginResult { Ok = false, Error = d.ContainsKey("error") ? d["error"] as string : "unknown error" };
                SaveToken(token);
                Username = username;
                LoggedIn = true;
                return new LoginResult { Ok = true, Username = username };
            }
            catch (WebException ex)
            {
                string body = ReadResponse(ex);
                var d = SimpleJson.TryParse(body);
                string msg = d != null && d.ContainsKey("error") ? d["error"] as string : ex.Message;
                if (d != null && d.ContainsKey("detail")) msg += "\n" + d["detail"];
                return new LoginResult { Ok = false, Error = msg };
            }
            catch (Exception ex)
            {
                return new LoginResult { Ok = false, Error = "Connection failed: " + ex.Message };
            }
        }

        public static LoginResult ValidateSaved()
        {
            try
            {
                string token = LoadToken();
                if (token == null) return new LoginResult { Ok = false, Error = "no saved session" };
                string hwid = GetHwid();
                string json = Post(Server + "/auth/validate", "{\"token\":" + JsonString(token) + ",\"hwid\":" + JsonString(hwid) + "}");
                var d = SimpleJson.Parse(json);
                bool valid = d.ContainsKey("valid") && d["valid"] is bool && (bool)d["valid"];
                if (!valid)
                {
                    ClearToken();
                    return new LoginResult { Ok = false, Error = d.ContainsKey("error") ? d["error"] as string : "session expired" };
                }
                Username = d.ContainsKey("username") ? d["username"] as string : "";
                LoggedIn = true;
                return new LoginResult { Ok = true, Username = Username };
            }
            catch
            {
                string token = LoadToken();
                if (token != null) { LoggedIn = true; Username = "offline"; return new LoginResult { Ok = true, Username = "offline" }; }
                return new LoginResult { Ok = false, Error = "cannot reach server" };
            }
        }

        public static void Logout()
        {
            try
            {
                string token = LoadToken();
                if (token != null) Post(Server + "/auth/logout", "{\"token\":" + JsonString(token) + "}");
            }
            catch { }
            ClearToken();
            LoggedIn = false;
            Username = null;
        }

        static string Post(string url, string body)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.ContentType = "application/json";
            req.Timeout = 10000;
            var data = Encoding.UTF8.GetBytes(body);
            req.ContentLength = data.Length;
            using (var s = req.GetRequestStream()) s.Write(data, 0, data.Length);
            using (var r = req.GetResponse())
            using (var sr = new StreamReader(r.GetResponseStream())) return sr.ReadToEnd();
        }

        static string ReadResponse(WebException ex)
        {
            if (ex.Response == null) return "";
            try { using (var sr = new StreamReader(ex.Response.GetResponseStream())) return sr.ReadToEnd(); } catch { return ""; }
        }

        static void SaveToken(string token)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(tokenFile));
                var plain = Encoding.UTF8.GetBytes(token);
                var enc = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
                File.WriteAllBytes(tokenFile, enc);
            }
            catch (Exception ex) { Log.Write("Auth save: " + ex.Message); }
        }

        static string LoadToken()
        {
            try
            {
                if (!File.Exists(tokenFile)) return null;
                var enc = File.ReadAllBytes(tokenFile);
                var plain = ProtectedData.Unprotect(enc, null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(plain);
            }
            catch { return null; }
        }

        static void ClearToken()
        {
            try { if (File.Exists(tokenFile)) File.Delete(tokenFile); } catch { }
        }

        internal static string JsonString(string s)
        {
            return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r") + "\"";
        }
    }

    class LoginResult
    {
        public bool Ok;
        public string Username;
        public string Error;
    }

    static class SimpleJson
    {
        public static System.Collections.Generic.Dictionary<string, object> Parse(string json)
        {
            var s = new System.Web.Script.Serialization.JavaScriptSerializer();
            return s.Deserialize<System.Collections.Generic.Dictionary<string, object>>(json);
        }
        public static System.Collections.Generic.Dictionary<string, object> TryParse(string json)
        {
            try { return Parse(json); } catch { return null; }
        }
    }
}

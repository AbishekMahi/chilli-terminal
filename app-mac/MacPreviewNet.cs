using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using WebKit;

// Requests in an incognito tab of an agent on a Mac. WebKit does not let Chilli see or answer the requests of a web view, so:
// what is stopped or offline is a rule of the block list, and holds for everything; an answer, changed headers and the content
// of a request are done by a script in the page around fetch and XMLHttpRequest, and hold for those alone.
partial class MainForm
{
    sealed partial class PreviewPane
    {
        const int MaxKept = 500,
            MaxKeptChars = 4 * 1000 * 1000,
            ToldPerSecond = 400,
            ToldCharsPerSecond = 4 * 1000 * 1000,
            RulesMs = 5000;
        const string OnlyScripted =
            "on a Mac only for fetch and XMLHttpRequest of the page: not for pictures, scripts, styles, pages, frames or workers";

        bool pvOffline;
        int pvReqNo;
        readonly Dictionary<string, string> pvBodies = new Dictionary<string, string>(); // answers of requests, by their id
        readonly ContentBudget pvKeptContent = new ContentBudget(MaxKeptChars, MaxKept); // headers, posted data and answers
        readonly PageGate pvGate = new PageGate(ToldPerSecond, ToldCharsPerSecond);

        void PvNetEnded()
        {
            pvOffline = false;
            pvBodies.Clear();
            pvKeptContent.Clear();
        }

        // The rules that come after those of PvRuleText: they win.
        string PvWithStops(string rules)
        {
            var more = new List<object>();
            void Block(string rx)
            {
                more.Add(
                    new Dictionary<string, object>
                    {
                        ["trigger"] = new Dictionary<string, object> { ["url-filter"] = rx, ["url-filter-is-case-sensitive"] = true },
                        ["action"] = new Dictionary<string, object> { ["type"] = "block" },
                    }
                );
            }
            foreach (var x in pvRoutes.Where(x => x.Stop))
                if (PreviewWords.UrlFilter(x.Pattern) is string rx)
                    Block(rx);
            if (pvOffline)
            {
                Block("^https?://");
                Block("^wss?://");
            }
            if (more.Count == 0)
                return rules;
            var add = JsonSerializer.Serialize(
                more,
                new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }
            );
            return rules.Substring(0, rules.Length - 1) + "," + add.Substring(1);
        }

        // The routes and offline, for the script in the page.
        string PvNetScriptNow()
        {
            return PvNetScript
                + "("
                + JsonSerializer.Serialize(
                    new
                    {
                        offline = pvOffline,
                        routes = pvRoutes.Select(x => new
                        {
                            re = x.Glob.ToString(),
                            stop = x.Stop,
                            status = x.Status,
                            body = x.Status > 0 ? System.Text.Encoding.UTF8.GetString(x.Body) : "",
                            headers = x
                                .Headers.Split("\r\n")
                                .Where(h => h.Contains(": "))
                                .Select(h => new[] { h.Substring(0, h.IndexOf(": ")), h.Substring(h.IndexOf(": ") + 2) }),
                            set = x.Set.Select(h => new[] { h.Key, h.Value }),
                            without = x.Without,
                        }),
                    }
                )
                + ")";
        }

        // After a change of the routes or of offline: the block list, then the script of this page and of the next ones.
        async Task PvNetChanged(CoreWebView2 c)
        {
            var done = new TaskCompletionSource<bool>();
            PvRules(() => done.TrySetResult(true));
            if (await Task.WhenAny(done.Task, Task.Delay(RulesMs)) != done.Task || pcore != c)
                throw new ActFailed("the block list could not be set");
            PvScripts();
            await PvPageScript(c.View, PvNetScriptNow(), WKContentWorld.Page);
        }

        async Task<string> PvNetCall(CoreWebView2 c, string method, JsonElement a)
        {
            if (!pvLab)
                throw new ActFailed(LabOnly);
            switch (method)
            {
                case "Network.setBlockedURLs":
                    if (pvRoutes.RemoveAll(x => x.Stop && PreviewWords.Stars(x.Pattern) > PreviewWords.MaxStopStars) > 0)
                        throw new ActFailed(
                            NotOnMac
                                + "stopping a pattern with more than "
                                + PreviewWords.MaxStopStars
                                + " stars (** counts as one). Use fewer"
                        );
                    var bad = pvRoutes.Where(x => x.Stop && PreviewWords.UrlFilter(x.Pattern) == null).ToList();
                    if (bad.Count > 0)
                    {
                        pvRoutes.RemoveAll(bad.Contains);
                        throw new ActFailed(NotOnMac + "stopping a pattern with blanks or letters that are not plain ASCII");
                    }
                    await PvNetChanged(c);
                    return "{}";
                case "Network.emulateNetworkConditions":
                    if (Tn(a, "latency") > 0)
                        throw new ActFailed(NotOnMac + "a slow network (WebKit cannot slow down what a page loads). on and off work");
                    pvOffline = Tb(a, "offline");
                    await PvNetChanged(c);
                    return "{}";
                default: // Network.getResponseBody
                    if (!pvBodies.TryGetValue(Js(a, "requestId"), out string body))
                        throw new InvalidOperationException("there is none");
                    return JsonSerializer.Serialize(new { body, base64Encoded = false });
            }
        }

        // A request that the script of the page wrote down. It is what the page says, like its console.
        void PvNetTold(JsonElement r, bool agentOk)
        {
            string T(string k, int max) => PreviewRedact.Cap(Js(r, k), max);
            string id = "q" + ++pvReqNo;
            string body = r.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.String ? T("body", MaxResult / 5) : null;
            if (!string.IsNullOrEmpty(body)) // an empty one would not count in the budget and stay
                pvBodies[id] = body;
            string Pairs(string k) =>
                r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Object && v.GetRawText().Length <= MaxHeadersKept
                    ? v.GetRawText()
                    : "";
            int status = (int)Tn(r, "status");
            string error = T("error", 200);
            int ms = (int)Math.Clamp(Tn(r, "ms"), 0, int.MaxValue);
            var shown = new NetEntry
            {
                id = id,
                method = T("method", 30),
                type = T("type", 30),
                url = T("url", 4000),
                status = status,
                error = error,
                ms = ms,
                asked = Pairs("asked"),
                answered = Pairs("answered"),
                posted = T("posted", MaxResult / 5),
                agentOk = agentOk,
            };
            PvKeep(shown, PvAddNet(shown, status >= 400 || error.Length > 0 || ms >= SlowRequestMs), body?.Length ?? 0);
        }

        // The content of a request counts against one limit; the oldest loses it first.
        void PvKeep(NetEntry shown, NetEntry kept, int bodyChars)
        {
            long size = kept.asked.Length + kept.answered.Length + kept.posted.Length + bodyChars;
            if (size == 0)
                return;
            pvKeptContent.Add(
                size,
                () =>
                {
                    foreach (var x in new[] { shown, kept })
                        x.asked = x.answered = x.posted = "";
                    pvBodies.Remove(kept.id);
                }
            );
        }

        // ---- What the answers of these calls have to say ----

        partial void PvOnThisSystem(string call, JsonElement r, ref string answer)
        {
            string note = call switch
            {
                "preview.route" when Ts(r, "do") != "list" && Ts(r, "do") != "remove" => Tb(r, "stop")
                    ? "stopping holds for everything the page loads"
                    : "an answer and changed headers hold " + OnlyScripted + ". Frames that are open need a reload",
                "preview.request" => "headers and content are known " + OnlyScripted + "; not what the browser adds itself, like cookies",
                "preview.online" when Ts(r, "how") == "off" => "offline: nothing loads over the network. Connections that are open stay",
                "preview.permission" when !Tb(r, "off") =>
                    "the page gets only the made-up place of emulate --place, without asking; navigator.permissions still says what WebKit says",
                _ => null,
            };
            if (note == null)
                return;
            var o = System.Text.Json.Nodes.JsonNode.Parse(answer) as System.Text.Json.Nodes.JsonObject;
            if (o == null || o["ok"]?.GetValue<bool>() != true)
                return;
            o["note"] = note;
            answer = o.ToJsonString(PvJson);
        }

        // A permission of a page. Notifications cannot be given: an app's web view has no way for that.
        string pvPlaceScript;

        partial void PvPermitHere(string name, bool off, ref string no)
        {
            if (name == "notifications")
            {
                if (!off)
                    no = NotOnMac + "giving a page the permission for notifications (macOS gives the web view of an app no way for that)";
                return;
            }
            if (off)
                PvSetPlace(
                    "Object.defineProperty(Navigator.prototype,'geolocation',{configurable:true,get:()=>{const no=(f,e)=>e&&setTimeout(()=>e({code:1,PERMISSION_DENIED:1,message:'User denied Geolocation'}));return{getCurrentPosition:no,watchPosition(f,e){no(f,e);return 1},clearWatch(){}}}})"
                );
            else if (pvPlaceScript != null && pvPageScripts.Any(x => x.Key == "place"))
                PvSetPlace(pvPlaceScript);
        }

        async void PvSetPlace(string script)
        {
            if (pcore != null)
                await PvSetNow(pcore, "place", script);
        }

        // Keeps a real click from doing what reaches out of the page: a clipboard, a share sheet, a picker of macOS.
        // In incognito tabs of agents only. A page that works around it gets what a click of the user would give it.
        const string PvLabGuard =
            "(()=>{const no=()=>Promise.reject(new DOMException('not allowed here','NotAllowedError'));"
            + "try{if(window.Clipboard)for(const k of ['read','readText','write','writeText'])Clipboard.prototype[k]=no}catch(e){}"
            + "try{if(navigator.share)Navigator.prototype.share=no}catch(e){}"
            + "try{const x=Document.prototype.execCommand;Document.prototype.execCommand=function(c,...a){return /^(copy|cut|paste)$/i.test(c)?false:x.call(this,c,...a)}}catch(e){}"
            + "try{for(const T of [HTMLInputElement,HTMLSelectElement])if(T.prototype.showPicker)T.prototype.showPicker=function(){throw new DOMException('not allowed here','NotAllowedError')}}catch(e){}"
            + "try{const c=HTMLElement.prototype.click;HTMLInputElement.prototype.click=function(){if(!/^(color|date|month|week|time|datetime-local)$/.test(this.type))c.call(this)}}catch(e){}})()";

        const string PvNetScript = """
(cfg=>{'use strict';
if(window.__chilliNet){window.__chilliNet.set(cfg);return}
const h=window.webkit&&webkit.messageHandlers&&webkit.messageHandlers.pvlog,post=h&&h.postMessage.bind(h),S=JSON.stringify,MAX=200000;
let routes=[],off=false,n=0;setInterval(()=>{n=0},1000);
const tell=o=>{if(post&&n++<200)try{post(S(o))}catch(e){}};
const set=c=>{routes=c.routes.map(r=>({...r,re:new RegExp(r.re,'s')}));if(off!==c.offline){off=c.offline;dispatchEvent(new Event(off?'offline':'online'))}};
Object.defineProperty(window,'__chilliNet',{value:{set}});
const line=Object.getOwnPropertyDescriptor(Navigator.prototype,'onLine');
if(line)Object.defineProperty(Navigator.prototype,'onLine',{configurable:true,get(){return off?false:line.get.call(this)}});
const find=u=>{for(let i=routes.length-1;i>=0;i--)if(!routes[i].stop&&routes[i].re.test(u))return routes[i]};
const empty=s=>s===204||s===205||s===304;
const textual=t=>!/event-stream/.test(t)&&(!t||/^text\/|json|xml|javascript|urlencoded/.test(t));
const words=async res=>{if(!res.body||!textual(res.headers.get('content-type')||''))return '';const r=res.body.getReader(),d=new TextDecoder();let t='';while(t.length<MAX){const x=await r.read();if(x.done)return t;t+=d.decode(x.value,{stream:true})}r.cancel();return t.slice(0,MAX)};
const F=window.fetch;
window.fetch=async function(input,init){
let q;try{q=new Request(input,init)}catch(e){return F.apply(window,arguments)}
const at=performance.now(),rec={k:'req',type:'Fetch',method:q.method,url:q.url,asked:Object.fromEntries(q.headers)};
const posted=q.body!==null||init&&init.body?q.clone().text().then(t=>t.slice(0,MAX),()=>''):Promise.resolve('');
const done=async more=>{Object.assign(rec,more,{ms:Math.round(performance.now()-at),posted:await posted});tell(rec)};
if(off){done({error:'offline'});throw new TypeError('Load failed')}
const r=find(q.url);
if(r&&r.status){const res=new Response(empty(r.status)?null:r.body,{status:r.status,headers:r.headers});Object.defineProperty(res,'url',{value:q.url});done({status:r.status,answered:Object.fromEntries(res.headers),body:r.body});return res}
if(r){const hs=new Headers(q.headers);r.without.forEach(x=>hs.delete(x));r.set.forEach(([k,v])=>hs.set(k,v));q=new Request(q,{headers:hs});rec.asked=Object.fromEntries(q.headers)}
let res;try{res=await F.call(window,q)}catch(e){done({error:String(e&&e.message||e)});throw e}
words(res.clone()).catch(()=>'').then(body=>done({status:res.status,answered:Object.fromEntries(res.headers),body}));
return res};
const X=XMLHttpRequest.prototype,open=X.open,send=X.send,header=X.setRequestHeader,of=new WeakMap();
X.open=function(method,url,sync,...a){let u=String(url);try{u=new URL(u,document.baseURI).href}catch(e){}of.set(this,{method:String(method).toUpperCase(),url:u,later:sync===undefined||!!sync,asked:{},rule:find(u)});return open.call(this,method,url,sync===undefined?true:sync,...a)};
X.setRequestHeader=function(k,v){const s=of.get(this);if(s){s.asked[k]=String(v);if(s.rule&&!s.rule.status)return}return header.call(this,k,v)};
const give=(x,v)=>{for(const k in v)Object.defineProperty(x,k,{configurable:true,get:()=>v[k]})};
X.send=function(body){
const s=of.get(this);if(!s)return send.call(this,body);
const x=this,at=performance.now(),rec={k:'req',type:'XHR',method:s.method,url:s.url,asked:s.asked,posted:typeof body==='string'||body instanceof URLSearchParams?String(body).slice(0,MAX):body?'[not text]':''};
const done=more=>{Object.assign(rec,more,{ms:Math.round(performance.now()-at)});tell(rec)};
const r=s.rule;
if(off||r&&r.status){
const fake=()=>{if(off){give(x,{readyState:4,status:0,statusText:'',responseText:'',response:null});done({error:'offline'});x.dispatchEvent(new Event('readystatechange'));x.dispatchEvent(new ProgressEvent('error'));x.dispatchEvent(new ProgressEvent('loadend'));return}
const hs=new Headers(r.headers),kind=x.responseType;let body=r.body,data=body;
if(kind==='json'){try{data=JSON.parse(body)}catch(e){data=null}}else if(kind==='arraybuffer')data=new TextEncoder().encode(body).buffer;else if(kind==='blob')data=new Blob([body],{type:hs.get('content-type')||''});else if(kind==='document')data=null;
const v={readyState:4,status:r.status,statusText:'',response:data,responseURL:s.url,responseXML:null};if(!kind||kind==='text')v.responseText=body;
give(x,v);x.getResponseHeader=k=>hs.get(k);x.getAllResponseHeaders=()=>[...hs].map(([k,v])=>k+': '+v+'\r\n').join('');
done({status:r.status,answered:Object.fromEntries(hs),body});
x.dispatchEvent(new Event('readystatechange'));x.dispatchEvent(new ProgressEvent('load'));x.dispatchEvent(new ProgressEvent('loadend'))};
if(off&&!s.later){done({error:'offline'});throw new DOMException('Load failed','NetworkError')}
if(s.later)setTimeout(fake);else fake();return}
if(r){const out={};for(const k in s.asked)if(!r.without.some(w=>w.toLowerCase()===k.toLowerCase()))out[k]=s.asked[k];for(const[k,v]of r.set){for(const o in out)if(o.toLowerCase()===k.toLowerCase())delete out[o];out[k]=v}for(const k in out)header.call(x,k,out[k]);rec.asked=out}
x.addEventListener('loadend',()=>{let body='';try{if(!x.responseType||x.responseType==='text')body=x.responseText.slice(0,MAX);else if(x.responseType==='json')body=S(x.response).slice(0,MAX)}catch(e){}
const answered={};for(const l of x.getAllResponseHeaders().trim().split(/[\r\n]+/)){const i=l.indexOf(':');if(i>0)answered[l.slice(0,i)]=l.slice(i+1).trim()}
done({status:x.status,error:x.status?'':'failed',answered,body})},{once:true});
return send.call(x,body)};
})
""";
    }
}

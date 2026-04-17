using System;
using System.IO;
using System.Linq;
using UnityEngine;
using YARG.Song;
using YARG.Core.Song;
using System.Net;
using System.Threading;
using System.Text;
using Newtonsoft.Json;

namespace YARG.Menu.MusicLibrary
{
    public partial class MusicLibraryMenu
    {

        // Http related code
        private HttpListener              _httpListener;
        private CancellationTokenSource   _cts;

        protected void StartWebServer()
        {
            if (_httpListener != null) return;

            // Http related code
            _httpListener = new HttpListener();
            _httpListener.Prefixes.Add("http://+:8080/");
            _httpListener.AuthenticationSchemes = AuthenticationSchemes.Anonymous;
            _httpListener.Start();

            _cts = new CancellationTokenSource();

            ListenLoopAsync(_cts.Token);
        }

        private async void ListenLoopAsync(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested && _httpListener?.IsListening == true)
                {
                    HttpListenerContext context;

                    try
                    {
                        context = await _httpListener.GetContextAsync();
                    }
                    catch (ObjectDisposedException)
                    {
                        break; // listener stopped
                    }
                    catch (HttpListenerException)
                    {
                        break; // listener stopped / aborted
                    }

                    // Handle the request (on a background thread)
                    HandleRequest(context);
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"Web server loop error: {ex}");
            }
        }

        protected void StopWebServer()
        {
            _cts?.Cancel();

            if (_httpListener != null)
            {
                try
                {
                    if (_httpListener.IsListening)
                    {
                        _httpListener.Stop();
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"Error while stopping HttpListener: {ex}");
                }

                _httpListener.Close();
                _httpListener = null;
            }

            _cts?.Dispose();
            _cts = null;
        }

        private void HandleRequest(HttpListenerContext context)
        {

            if (_httpListener == null || !_httpListener.IsListening)
            {
                // Listener stopped while request was in flight, just close the response.
                try
                {
                    context.Response.OutputStream.Close();
                }
                catch
                {
                    // ignore
                }
                return;
            }

            var request  = context.Request;
            var response = context.Response;

            try
            {
                string path   = request.Url.AbsolutePath; // e.g. "/songs", "/songs/123"
                string method = request.HttpMethod;       // e.g. "GET", "POST"

                Debug.Log(context.Request.RawUrl);
                if (method == "POST" && path.StartsWith("/api/songsList/select"))
                {
                    response.AddHeader("Access-Control-Allow-Origin", "*");
                    var hash = path.Replace("/api/songsList/select/","");
                    if (!string.IsNullOrEmpty(hash))
                    {
                        if (SongContainer.SongsByHash.TryGetValue(HashWrapper.FromString(hash), out var songList))
                        {
                            var song = songList.Count > 0 ? songList[0] : null;
                            if (song != null)
                            {
                                Debug.Log("Switching to a song requested from webserver: " + song.Name);

                                // All of this is safe because we're on Unity main thread
                                _currentSong = song;
                                UpdateSearch(true);
                                OnSelectedIndexChanged();

                                bool setListNotEmpty = ShowPlaylist.Count > 0;
                                if (setListNotEmpty)
                                {
                                    AddToPlaylist();
                                }
                            }
                        }
                    }
                }
                else if (method == "GET" && path == "/api/songsList")
                {
                    HandleGetSongs(request, response);
                }
                else if (method == "GET" && path == "/")
                {
                    // Build and send the HTML response
                    response.ContentType = "text/html; charset=utf-8";

                    using var output = new StreamWriter(response.OutputStream, System.Text.Encoding.UTF8);
                    output.Write("<html><head>");
                    output.Write("<link rel=\"stylesheet\" href=\"https://cdn.jsdelivr.net/npm/bootstrap@5.3.2/dist/css/bootstrap.min.css\">");
                    output.Write("</head><body class=\"p-3\">");

                    // NOTE: onkeyup now calls debounced handler, not filterSongs directly
                    output.Write("<input id='filter' class='form-control mb-3' placeholder='Filter songs...' onkeyup='onFilterKeyup()'>");
                    output.Write("<table class='table table-hover table-sm'><tbody>");

                    foreach (var song in SongContainer.Songs)
                    {
                        output.Write(
                            "<tr><td><button class='btn btn-link p-0' onclick='selectSong(\"{0}\")'>{1} - {2}</button></td></tr>",
                            song.Hash.ToString(),
                            song.Artist,
                            song.Name
                        );
                    }

                    output.Write("</tbody></table>");

                    output.Write("<script>");
                    // debounce timer (in JS scope)
                    output.Write("let filterTimer=null;");
                    output.Write("function onFilterKeyup(){");
                    output.Write("  if(filterTimer) clearTimeout(filterTimer);");
                    output.Write("  filterTimer=setTimeout(filterSongs,1000);"); // 1 second debounce
                    output.Write("}");
                    output.Write("function filterSongs(){let f=document.getElementById('filter').value.toLowerCase();document.querySelectorAll('tbody tr').forEach(r=>{r.style.display=r.innerText.toLowerCase().includes(f)?'':'none';});}");
                    output.Write("function selectSong(h){fetch('/api/songsList/select/'+h,{method:'POST'});}");
                    output.Write("</script>");

                    output.Write("</body></html>");
                }
                else
                {
                    response.StatusCode = 404;
                }

            }
            catch (Exception ex)
            {
                Debug.LogError($"Error handling web request: {ex}");
            }
            finally
            {
                try
                {
                    context.Response.OutputStream.Close();
                }
                catch
                {
                    // ignore
                }
            }

        }


        private void HandleGetSongs(HttpListenerRequest request, HttpListenerResponse response)
        {
            response.StatusCode  = 200;
            response.ContentType = "application/json; charset=utf-8";
            response.AddHeader("Access-Control-Allow-Origin", "*");
            // Project your internal song objects into a DTO suitable for the API
            var dto = SongContainer.Songs.Select(s => new
            {
                hash   = s.Hash.ToString(),
                artist = s.Artist.Original,
                name   = s.Name.Original,
                album  = s.Album.Original,
                genre  = s.Genre.Original,
                length = s.SongLengthSeconds,
                // add fields as needed
            });

            string json = JsonConvert.SerializeObject(dto);

            using var writer = new StreamWriter(response.OutputStream, Encoding.UTF8);
            writer.Write(json);
        }

    }
}
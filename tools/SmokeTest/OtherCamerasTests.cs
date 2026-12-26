using System;
using System.Collections;
using System.Linq;
using Photon.Pun;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>The pictures the game makes beside the mountain's, drawn the plain way (see FewLists): the same as in the game.</summary>
internal sealed partial class Runner
{
    /// <summary>What a camera with a picture of its own draws into it, right now.</summary>
    private Color32[] OwnPicture(Camera camera)
    {
        RenderTexture into = camera.targetTexture, before = RenderTexture.active;
        camera.Render();
        Texture2D picture = new Texture2D(into.width, into.height, TextureFormat.RGBA32, false);
        RenderTexture.active = into;
        picture.ReadPixels(new Rect(0f, 0f, into.width, into.height), 0, 0, false);
        RenderTexture.active = before;
        shotWide = into.width;
        shotHigh = into.height;
        Color32[] dots = picture.GetPixels32();
        Destroy(picture);
        return dots;
    }

    /// <summary>Each camera that draws into a picture of its own: as in the game, the plain way, and as in the game again, all in one frame.</summary>
    private int SameInEachCamera(string where)
    {
        int looked = 0;
        foreach (Camera camera in FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.InstanceID))
        {
            if (camera == MainCamera.instance.cam)
            {
                continue;
            }
            string name = MoveWatch.Owner(camera.transform);
            if (camera.targetTexture == null)
            {
                Info($"cameras: {where}: '{name}' has no picture of its own", $"on {camera.isActiveAndEnabled}, layers {camera.cullingMask:X}");
                continue;
            }
            try
            {
                FewLists.Off = true;
                Color32[] before = OwnPicture(camera);
                FewLists.Off = false;
                int taken = FewLists.Taken;
                Color32[] with = OwnPicture(camera);
                taken = FewLists.Taken - taken;
                FewLists.Off = true;
                Color32[] after = OwnPicture(camera);
                FewLists.Off = false;
                var own = Differ(before, after);
                var off = Differ(after, with);
                int colours = after.Select(d => (d.r >> 3) << 16 | (d.g >> 3) << 8 | d.b >> 3).Distinct().Count();
                string told = $"{Told(off)}; the game's own from picture to picture: {Told(own)}; {shotWide} x {shotHigh} dots ({camera.targetTexture.antiAliasing} samples), {colours} colours; {taken} steps the plain way; on {camera.isActiveAndEnabled}";
                if (colours < 2 || taken == 0)
                {
                    Info($"cameras: {where}: nothing to see in the picture of '{name}'", told);
                    continue;
                }
                looked++;
                bool same = off.dots <= Mathf.Max(20, own.dots * 2) && off.most <= Mathf.Max(1, own.most);
                Check($"{where}: the picture of '{name}' is the same drawn the plain way", same, told);
                string file = $"camera-{new string(name.Where(char.IsLetterOrDigit).ToArray())}-{looked}";
                SavePicture(file + "-is", after);
                if (!same)
                {
                    SavePicture(file + "-plain", with);
                    SavePicture(file + "-apart", Apart(after, with));
                }
            }
            catch (Exception ex)
            {
                Fail($"cameras: {where}: '{name}'", ex.ToString());
            }
            finally
            {
                FewLists.Off = false;
            }
        }
        return looked;
    }

    private static readonly (string name, Action begin)[] PlainWay = { ("every step drawn the plain way", () => FewLists.Off = false) };

    /// <summary>The picture on the screen, whatever stands open on it.</summary>
    private IEnumerator SameOnTheScreen(string where) => Frozen(where, PlainWay, () => FewLists.Off = true, "screen", true);

    /// <summary>
    /// "-Only othercameras": at the airport the picture on the screen, with the boarding pass and with the passport open too; and the pictures of the
    /// other cameras: the scout in the passport, the mirrors, the photo booth, the title of a part of the mountain, the guidebook's pages. (In the
    /// climb, with "spottrials", those of the map: the Mesa's mirages.)
    /// </summary>
    private IEnumerator OtherCameras()
    {
        GUIManager gui = GUIManager.instance;
        AirportPhotoboothKiosk booth = FindAnyObjectByType<AirportPhotoboothKiosk>(FindObjectsInactive.Include);
        PassportManager passport = PassportManager.instance;
        RenderTexture boothHad = booth != null ? booth.actualCamera.targetTexture : null;
        GameObject made = null;
        bool canvas = gui.heroCanvasObject.activeSelf, title = gui.heroObject.activeSelf;
        string text = gui.heroText.text;
        try
        {
            if (gui.boardingPass.isOpen)
            {
                gui.boardingPass.Close();
                yield return new WaitForSecondsRealtime(1.5f);
            }
            yield return SameOnTheScreen("the airport");
            gui.boardingPass.Open();
            yield return new WaitForSecondsRealtime(2f);
            yield return SameOnTheScreen("the boarding pass");
            gui.boardingPass.Close();
            yield return new WaitForSecondsRealtime(1.5f);
            passport.ToggleOpen();
            yield return new WaitForSecondsRealtime(2f);
            yield return SameOnTheScreen("the passport");
            if (booth != null)
            {
                booth.actualCamera.targetTexture = booth.photoTextures[0];
            }
            Guidebook book = SingletonAsset<ItemDatabase>.Instance.itemLookup.Values.OfType<Guidebook>().FirstOrDefault(g => !g.isSinglePage);
            if (book != null)
            {
                made = PhotonNetwork.InstantiateItemRoom(book.gameObject.name, Local.Center + Local.data.lookDirection_Flat * 1.5f + Vector3.up, Quaternion.identity);
                yield return new WaitForSecondsRealtime(0.5f);
                Guidebook open = made.GetComponent<Guidebook>();
                open.ToggleGuidebook_RPC(true);
                // (Nobody holds it.)
                open.isOpen = false;
            }
            gui.heroCanvasObject.SetActive(true);
            gui.heroObject.SetActive(true);
            gui.heroText.text = "THE ALPS";
            yield return new WaitForSecondsRealtime(0.5f);
            int looked = SameInEachCamera("the airport");
            Check("the airport's other cameras were looked at", looked >= 3, $"{looked}");
        }
        finally
        {
            FewLists.Off = false;
            gui.heroText.text = text;
            gui.heroObject.SetActive(title);
            gui.heroCanvasObject.SetActive(canvas);
            if (booth != null)
            {
                booth.actualCamera.targetTexture = boothHad;
            }
            if (made != null)
            {
                PhotonNetwork.Destroy(made);
            }
            if (passport.isOpen)
            {
                passport.ToggleOpen();
            }
        }
        yield return new WaitForSecondsRealtime(1f);
    }
}

using System;
using System.Globalization;
using System.IO;
using UnityEngine;

/// <summary>
/// Simulates a period of production: every "day" is exported as its own scene id
/// (000001/, 000002/, ...) with a fixed number of images.
/// For every image (spawn) the number of defects is drawn again: with a chance of no defects at all, otherwise a count
/// from a range. Mondays have their own no-defect chance and range (e.g. more defective products after the weekend).
/// Put this on the same GameObject as the MainExporter.
/// </summary>
[AddComponentMenu("Cad2Render/Production Day Iterator")]
public class ProductionDayIterator : SceneIteratorInterface
{
    [Header("Production period")]
    public int numberOfDays = 30;
    public int imagesPerDay = 50;
    [Tooltip("Date of the first day, format yyyy-MM-dd. Used to determine the weekdays.")]
    public string startDate = "2026-11-02";

    [Header("Defects (drawn per image)")]
    [Tooltip("Defect datasets whose nrOfDefects is set for every image. Restored to their original value when play mode stops.")]
    public CurveDefectGenerationData[] defectDatasets;
    [Tooltip("Chance (0-1) that an image on a normal day has no defects.")]
    [Range(0, 1)] public float noDefectChance = 0.7f;
    [Tooltip("Inclusive min/max number of defects on a normal day, when the image has defects.")]
    public Vector2Int normalDayDefects = new Vector2Int(3, 8);
    [Tooltip("Chance (0-1) that an image on a Monday has no defects.")]
    [Range(0, 1)] public float mondayNoDefectChance = 0.3f;
    [Tooltip("Inclusive min/max number of defects on a Monday, when the image has defects.")]
    public Vector2Int mondayDefects = new Vector2Int(3, 8);
    public int seed = 0;

    [Header("Ground truth")]
    [Tooltip("Writes productionDays.csv (settings per day) and productionImages.csv (defects per image) to the export output path.")]
    public bool writeGroundTruth = true;

    private MainExporter exporter;
    private RandomNumberGenerator rng;
    private DateTime firstDay;
    private int[] originalDefects;
    private string imagesCsvPath = null;

    // index of the image whose randomization is currently in the scene, and the number of defects it was made with
    private int imageIndex = 0;
    private int currentImageDefects = 0;
    // number of defects set in the datasets for the next randomization
    private int appliedDefects = 0;
    private bool finished = false;

    void Awake()
    {
        exporter = GetComponent<MainExporter>();
        rng = new RandomNumberGenerator(seed);

        if (!DateTime.TryParseExact(startDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out firstDay))
        {
            Debug.LogError("ProductionDayIterator: invalid startDate '" + startDate + "', expected yyyy-MM-dd. Using today.");
            firstDay = DateTime.Today;
        }
        numberOfDays = Math.Max(1, numberOfDays);
        imagesPerDay = Math.Max(1, imagesPerDay);

        if (defectDatasets == null)
            defectDatasets = new CurveDefectGenerationData[0];
        originalDefects = new int[defectDatasets.Length];
        for (int i = 0; i < defectDatasets.Length; i++)
            if (defectDatasets[i] != null)
                originalDefects[i] = defectDatasets[i].nrOfDefects;

        writeGroundTruthFiles();
        applyDefects(drawDefects(0));
    }

    void OnDestroy()
    {
        // the datasets are shared assets, changing them in play mode would otherwise be saved to disk
        for (int i = 0; i < defectDatasets.Length; i++)
            if (defectDatasets[i] != null)
                defectDatasets[i].nrOfDefects = originalDefects[i];
    }

    public override C2RPose GetPose()
    {
        throw new NotSupportedException("ProductionDayIterator does not provide poses. Disable 'importFromBOP' on the randomizers.");
    }

    // Called by the MainRandomizer right after a randomization, before that frame is rendered.
    public override void Next()
    {
        if (finished)
            return;

        // While not capturing (e.g. the "Randomize all" button) the new randomization just replaces
        // the pending image. While capturing, the previous image has been saved and this is the next one.
        bool capturing = exporter == null || exporter.capturing;
        if (capturing)
        {
            logImage(imageIndex, currentImageDefects); // the image that was just saved
            imageIndex++;
            if (imageIndex % imagesPerDay == 0)
            {
                int day = imageIndex / imagesPerDay;
                if (day >= numberOfDays)
                {
                    finished = true;
                    Debug.Log("ProductionDayIterator: finished simulating " + numberOfDays + " days.");
                    raiseLastSceneEnded();
                    return;
                }
                Debug.Log("ProductionDayIterator: start of day " + (day + 1) + " (" + firstDay.AddDays(day).ToString("yyyy-MM-dd ddd", CultureInfo.InvariantCulture) + ").");
                raiseNewSceneLoaded(); // increments the scene id of all exporters
            }
        }
        // the randomization that just happened used the defects applied before it
        currentImageDefects = appliedDefects;

        // Defects must be set before the next randomization, which is the next image while capturing.
        int nextImage = capturing ? imageIndex + 1 : imageIndex;
        int nextDay = nextImage / imagesPerDay;
        if (nextDay < numberOfDays)
            applyDefects(drawDefects(nextDay));
    }

    private bool isMonday(int day)
    {
        return firstDay.AddDays(day).DayOfWeek == DayOfWeek.Monday;
    }

    // Number of defects for one image of the given day: 0 with the no-defect chance, otherwise drawn from the range.
    private int drawDefects(int day)
    {
        bool monday = isMonday(day);
        float noDefects = monday ? mondayNoDefectChance : noDefectChance;
        Vector2Int range = monday ? mondayDefects : normalDayDefects;
        if (rng.Next() < noDefects)
            return 0;
        return rng.IntRange(Math.Min(range.x, range.y), Math.Max(range.x, range.y) + 1);
    }

    private void applyDefects(int defects)
    {
        appliedDefects = defects;
        foreach (var defectData in defectDatasets)
            if (defectData != null)
                defectData.nrOfDefects = defects;
    }

    private void writeGroundTruthFiles()
    {
        if (!writeGroundTruth || exporter == null || exporter.dataset == null || string.IsNullOrEmpty(exporter.dataset.outputPath))
            return;

        string outputPath = exporter.dataset.outputPath;
        if (!outputPath.EndsWith("/") && !outputPath.EndsWith("\\"))
            outputPath += "/";
        Directory.CreateDirectory(outputPath);

        using (var writer = new StreamWriter(outputPath + "productionDays.csv", false))
        {
            writer.WriteLine("day,date,weekday,sceneId,noDefectChance,minDefects,maxDefects");
            for (int day = 0; day < numberOfDays; day++)
            {
                DateTime date = firstDay.AddDays(day);
                bool monday = isMonday(day);
                Vector2Int range = monday ? mondayDefects : normalDayDefects;
                writer.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0},{1:yyyy-MM-dd},{2},{3:000000},{4},{5},{6}",
                    day + 1, date, date.DayOfWeek, exporter.dataset.sceneId + day,
                    monday ? mondayNoDefectChance : noDefectChance, Math.Min(range.x, range.y), Math.Max(range.x, range.y)));
            }
        }

        imagesCsvPath = outputPath + "productionImages.csv";
        File.WriteAllText(imagesCsvPath, "image,day,date,weekday,sceneId,file,nrOfDefects\n");
    }

    // One row per saved image. 'file' is the index of the image in its scene folder.
    private void logImage(int image, int defects)
    {
        if (imagesCsvPath == null)
            return;
        int day = image / imagesPerDay;
        DateTime date = firstDay.AddDays(day);
        int file = exporter != null ? exporter.fileCounter - 1 : image % imagesPerDay; // the exporter already counted the saved image
        File.AppendAllText(imagesCsvPath, string.Format(CultureInfo.InvariantCulture, "{0},{1},{2:yyyy-MM-dd},{3},{4:000000},{5},{6}\n",
            image, day + 1, date, date.DayOfWeek, exporter.dataset.sceneId + day, file, defects));
    }
}

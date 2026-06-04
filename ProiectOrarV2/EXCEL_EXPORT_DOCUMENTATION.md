# Excel Export Functionality

## Overview
The `ScheduleExporter` class provides functionality to export school schedules to Excel format (.xlsx) with formatted, color-coded timetables.

## Installation
The Excel export feature uses the **EPPlus** library (version 5.8.14).

```bash
dotnet add package EPPlus --version 5.8.14
```

## Usage

### Basic Export

```csharp
using ProiectOrarV2.Algorithm;
using ProiectOrarV2.Algorithm.Models;

// 1. Load your data
var data = new GetData();

// 2. Create or generate a schedule
var schedule = new Schedule();
// ... populate schedule with TimeSlots ...

// 3. Export to Excel
var exporter = new ScheduleExporter();
string filePath = exporter.ExportToExcel(schedule, data.Classes);

Console.WriteLine($"Schedule exported to: {filePath}");
```

### Custom File Path

```csharp
// Specify your own file path
string customPath = @"C:\MySchedules\Schedule_2024.xlsx";
string resultPath = exporter.ExportToExcel(schedule, data.Classes, customPath);
```

### Auto-Generated Filename
If no file path is provided, the exporter automatically generates a timestamped filename:
- Format: `Schedule_YYYYMMDD_HHMMSS.xlsx`
- Location: `C:\Users\IulianMohonea\PersonalStuff\Generated Schedules`

## Excel File Structure

The exported Excel file contains multiple sheets:

### 1. **Overview Sheet**
- Schedule generation date and time
- Validation status (Valid/Invalid)
- Statistics:
  - Total number of classes
  - Total scheduled lessons
  - Number of active teachers
- List of conflicts (if any)

### 2. **Class Sheets** (One per class)
Each class gets its own sheet with a weekly timetable:
- **Columns**: Monday through Friday
- **Rows**: Hours of the day (with time ranges)
- **Cells**: Subject name, teacher name, classroom
- **Color coding**: Each subject has a unique pastel color for easy identification

### 3. **Teachers Sheet**
Shows all scheduled lessons grouped by teacher.

## License
EPPlus 5.x uses a Polyform Noncommercial license. The code automatically sets:
```csharp
ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
```

For commercial use, purchase a license from [EPPlus Software](https://epplussoftware.com/).

## Troubleshooting

### Error: "File is being used by another process"
**Solution**: Close Excel if the file is already open.

### Error: "Access denied"
**Solution**: Ensure you have write permissions. Try saving to Desktop.

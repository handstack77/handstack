import json
import re
import sqlite3
from contextlib import closing
from pathlib import Path
from statistics import fmean, pstdev

GROUP_SIZE = 5
A2 = 0.577
D3 = 0.0
D4 = 2.114
D2 = 2.326


def read_measurements(connection_string, check_item_code):
    file_path = Path(re.search(r"file:([^;]+)", connection_string, re.IGNORECASE).group(1)).resolve()
    with closing(sqlite3.connect(f"{file_path.as_uri()}?mode=ro", uri=True)) as connection:
        connection.row_factory = sqlite3.Row
        item = connection.execute(
            "SELECT CheckItemName, Unit, LowerSpec, TargetValue, UpperSpec FROM MES_CheckItem WHERE CheckItemCode = ?",
            (check_item_code,),
        ).fetchone()
        rows = connection.execute(
            "SELECT GroupNo, MeasuredValue, MeasuredAt FROM MES_Measurement WHERE CheckItemCode = ? ORDER BY GroupNo, SampleNo",
            (check_item_code,),
        ).fetchall()
    return item, rows


def find_violations(means, center, sigma):
    violations = {}

    def mark(index, message):
        violations.setdefault(index, []).append(message)

    for index, value in enumerate(means):
        if abs(value - center) > 3 * sigma:
            mark(index, "관리 한계를 벗어남")

        recent = means[max(0, index - 7):index + 1]
        if len(recent) == 8 and (all(item > center for item in recent) or all(item < center for item in recent)):
            mark(index, "중심선 한쪽에 8점 연속")

        recent = means[max(0, index - 5):index + 1]
        pairs = list(zip(recent, recent[1:]))
        if len(recent) == 6 and (all(a < b for a, b in pairs) or all(a > b for a, b in pairs)):
            mark(index, "6점 연속 증가 또는 감소")

    return violations


def judge_capability(cpk):
    if cpk >= 1.67:
        return "매우 충분"
    if cpk >= 1.33:
        return "충분"
    if cpk >= 1.0:
        return "관리 필요"
    return "부족"


def analyze(item, rows):
    groups = {}
    for row in rows:
        groups.setdefault(row["GroupNo"], []).append(row)

    complete = [(number, samples) for number, samples in groups.items() if len(samples) == GROUP_SIZE]
    if len(complete) < 2:
        raise ValueError("관리도를 계산하려면 측정값 5개로 된 부분군이 두 개 이상 필요합니다")

    means = [fmean(row["MeasuredValue"] for row in samples) for _, samples in complete]
    ranges = [max(row["MeasuredValue"] for row in samples) - min(row["MeasuredValue"] for row in samples) for _, samples in complete]
    center = fmean(means)
    mean_range = fmean(ranges)
    if mean_range == 0:
        raise ValueError("측정값이 모두 같아 관리 한계를 계산할 수 없습니다")

    upper_limit = center + A2 * mean_range
    lower_limit = center - A2 * mean_range
    violations = find_violations(means, center, (upper_limit - center) / 3)
    within_sigma = mean_range / D2
    overall_sigma = pstdev(row["MeasuredValue"] for _, samples in complete for row in samples)
    cp = (item["UpperSpec"] - item["LowerSpec"]) / (6 * within_sigma)
    cpk = min(item["UpperSpec"] - center, center - item["LowerSpec"]) / (3 * within_sigma)
    ppk = min(item["UpperSpec"] - center, center - item["LowerSpec"]) / (3 * overall_sigma)

    points = [
        {
            "GroupNo": number,
            "MeasuredAt": samples[0]["MeasuredAt"],
            "MeanValue": round(means[index], 4),
            "RangeValue": round(ranges[index], 4),
            "CenterLine": round(center, 4),
            "UpperLimit": round(upper_limit, 4),
            "LowerLimit": round(lower_limit, 4),
            "RangeUpperLimit": round(D4 * mean_range, 4),
            "RangeLowerLimit": round(D3 * mean_range, 4),
            "ViolationYN": "Y" if index in violations else "N",
            "Message": ", ".join(violations.get(index, [])),
        }
        for index, (number, samples) in enumerate(complete)
    ]
    summary = {
        "CheckItemName": item["CheckItemName"],
        "Unit": item["Unit"],
        "GroupCount": len(complete),
        "CenterLine": round(center, 4),
        "Cp": round(cp, 2),
        "Cpk": round(cpk, 2),
        "Ppk": round(ppk, 2),
        "Judgement": judge_capability(cpk),
        "ViolationCount": len(violations),
    }
    return points, summary


class MES050:
    @staticmethod
    def GF01(parameters, dataContext):
        context = json.loads(dataContext)
        item, rows = read_measurements(context["connectionString"], str(parameters["CheckItemCode"]))
        if item is None:
            raise ValueError("검사 항목을 찾을 수 없습니다")

        points, summary = analyze(item, rows)
        return json.dumps({"Points": points, "Summary": [summary]}, ensure_ascii=False)

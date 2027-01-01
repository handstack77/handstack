'use strict';
const path = require('path');
const sqlite3 = require('sqlite3');

const WORK_START = 9 * 60;
const WORK_END = 18 * 60;
const RULES = {
    DUE: { name: '납기 빠른 순', compare: (a, b) => a.DueDate.localeCompare(b.DueDate) || a.Priority - b.Priority },
    SHORT: { name: '작업 시간 짧은 순', compare: (a, b) => a.totalMinutes - b.totalMinutes },
    PRIORITY: { name: '우선순위 순', compare: (a, b) => a.Priority - b.Priority || a.DueDate.localeCompare(b.DueDate) }
};

function openDatabase(connectionString) {
    const filePath = connectionString.match(/file:([^;]+)/i)[1];
    return new Promise((resolve, reject) => {
        const database = new sqlite3.Database(path.resolve(filePath), sqlite3.OPEN_READONLY, (error) => error ? reject(error) : resolve(database));
    });
}

function select(database, sql) {
    return new Promise((resolve, reject) => database.all(sql, (error, rows) => error ? reject(error) : resolve(rows)));
}

function toWorkTime(date) {
    const result = new Date(date);
    if (result.getSeconds() > 0 || result.getMilliseconds() > 0) {
        result.setMinutes(result.getMinutes() + 1, 0, 0);
    }

    if (result.getHours() * 60 + result.getMinutes() >= WORK_END) {
        result.setDate(result.getDate() + 1);
        result.setHours(0, WORK_START, 0, 0);
    }
    else if (result.getHours() * 60 + result.getMinutes() < WORK_START) {
        result.setHours(0, WORK_START, 0, 0);
    }

    while (result.getDay() === 0 || result.getDay() === 6) {
        result.setDate(result.getDate() + 1);
        result.setHours(0, WORK_START, 0, 0);
    }

    return result;
}

function addWorkMinutes(start, minutes) {
    let current = toWorkTime(start);
    let remain = minutes;
    while (true) {
        const available = WORK_END - (current.getHours() * 60 + current.getMinutes());
        if (remain <= available) {
            current.setMinutes(current.getMinutes() + remain);
            return current;
        }

        remain -= available;
        current.setHours(0, WORK_END, 0, 0);
        current = toWorkTime(current);
    }
}

function parseTime(text) {
    return new Date(text.replace(' ', 'T'));
}

function formatTime(date) {
    const pad = (value) => String(value).padStart(2, '0');
    return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())} ${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

function groupOrders(operations, freeTimes, now) {
    const orders = new Map();
    for (const operation of operations) {
        operation.minutes = operation.SetupMinutes + Math.ceil(operation.InputQty * operation.CycleSeconds / 60);
        if (operation.Status === 'RUN') {
            const remainEnd = new Date(now.getTime() + Math.ceil(operation.RemainQty * operation.CycleSeconds / 60) * 60000);
            const plannedEnd = operation.PlanEnd ? parseTime(operation.PlanEnd) : now;
            operation.end = new Date(Math.max(remainEnd, plannedEnd));
            freeTimes.set(operation.EquipmentCode, operation.end);
        }

        const order = orders.get(operation.WorkOrderNo) || { ...operation, totalMinutes: 0, operations: [] };
        order.totalMinutes += operation.minutes;
        order.operations.push(operation);
        orders.set(operation.WorkOrderNo, order);
    }

    return [...orders.values()];
}

function findFastest(operation, equipments, freeTimes, ready) {
    const candidates = equipments
        .filter((equipment) => equipment.ProcessCode === operation.ProcessCode && equipment.Status !== 'ALARM')
        .map((equipment) => {
            const start = toWorkTime(new Date(Math.max(ready, freeTimes.get(equipment.EquipmentCode))));
            return { EquipmentCode: equipment.EquipmentCode, start, end: addWorkMinutes(start, operation.minutes) };
        });
    candidates.sort((a, b) => a.end - b.end || a.EquipmentCode.localeCompare(b.EquipmentCode));
    return candidates[0];
}

function assignOrder(order, equipments, orderFreeTimes, now) {
    const assigned = [];
    let ready = now;
    for (const operation of order.operations) {
        if (operation.Status === 'RUN') {
            ready = operation.end;
            continue;
        }

        const fastest = findFastest(operation, equipments, orderFreeTimes, ready);
        if (!fastest) {
            return { assigned: [], missingProcess: operation.ProcessName };
        }

        assigned.push({ ...fastest, operation });
        orderFreeTimes.set(fastest.EquipmentCode, fastest.end);
        ready = fastest.end;
    }

    return { assigned, finishAt: formatTime(ready) };
}

function summarize(order, result) {
    const summary = { WorkOrderNo: order.WorkOrderNo, ItemName: order.ItemName, DueDate: order.DueDate };
    if (result.missingProcess) {
        return { ...summary, FinishAt: '', LateYN: 'Y', Message: `${result.missingProcess} 공정에 사용할 설비가 없습니다` };
    }

    const isLate = result.finishAt.slice(0, 10) > order.DueDate;
    return { ...summary, FinishAt: result.finishAt, LateYN: isLate ? 'Y' : 'N', Message: isLate ? '납기 지연 예상' : '납기 이내' };
}

function buildSchedule(operations, equipments, ruleID, now) {
    const freeTimes = new Map(equipments.map((equipment) => [equipment.EquipmentCode, now]));
    const orders = groupOrders(operations, freeTimes, now);
    orders.sort((a, b) => RULES[ruleID].compare(a, b) || a.WorkOrderNo.localeCompare(b.WorkOrderNo));

    const schedule = [];
    const summaries = [];
    for (const order of orders) {
        const result = assignOrder(order, equipments, new Map(freeTimes), now);
        summaries.push(summarize(order, result));
        for (const item of result.assigned) {
            freeTimes.set(item.EquipmentCode, item.end);
            schedule.push({
                WorkOrderNo: order.WorkOrderNo,
                OpSeq: item.operation.OpSeq,
                ItemName: order.ItemName,
                ProcessName: item.operation.ProcessName,
                EquipmentCode: item.EquipmentCode,
                PlanStart: formatTime(item.start),
                PlanEnd: formatTime(item.end),
                Minutes: item.operation.minutes
            });
        }
    }

    schedule.sort((a, b) => a.EquipmentCode.localeCompare(b.EquipmentCode) || a.PlanStart.localeCompare(b.PlanStart));
    return { schedule, summaries };
}

async function suggestSchedule(parameters, dataContext) {
    const ruleID = parameters.find((item) => item.parameterName === 'Rule')?.value || 'DUE';
    if (Object.hasOwn(RULES, ruleID) === false) {
        throw new Error(`일정 규칙 '${ruleID}'을 찾을 수 없습니다`);
    }

    const database = await openDatabase(dataContext.connectionString);
    try {
        const equipments = await select(database, 'SELECT EquipmentCode, ProcessCode, Status FROM MES_Equipment ORDER BY EquipmentCode');
        const operations = await select(database, `
SELECT P.WorkOrderNo, P.OpSeq, P.ProcessCode, P.ProcessName, P.EquipmentCode, P.Status, P.PlanEnd, P.SetupMinutes, P.CycleSeconds
    , P.InputQty, P.RemainQty, W.DueDate, W.Priority, I.ItemName
FROM MES_OperationProgress P
    INNER JOIN MES_WorkOrder W ON W.WorkOrderNo = P.WorkOrderNo
    INNER JOIN DMO_Item I ON I.ItemCode = W.ItemCode
WHERE W.Status IN ('PLANNED', 'RELEASED', 'RUNNING')
    AND P.Status <> 'DONE'
ORDER BY P.WorkOrderNo, P.OpSeq`);

        const { schedule, summaries } = buildSchedule(operations, equipments, ruleID, new Date());
        return {
            Schedule: schedule,
            Orders: summaries,
            Summary: [{
                RuleName: RULES[ruleID].name,
                ScheduleCount: schedule.length,
                OrderCount: summaries.length,
                LateCount: summaries.filter((item) => item.LateYN === 'Y').length,
                LastEnd: schedule.reduce((last, item) => item.PlanEnd > last ? item.PlanEnd : last, '')
            }]
        };
    }
    finally {
        database.close();
    }
}

module.exports = {
    GF01: (callback, moduleID, parameters, dataContext) => {
        suggestSchedule(parameters, dataContext).then(
            (result) => callback(null, result),
            (error) => callback(error, null));
    }
};

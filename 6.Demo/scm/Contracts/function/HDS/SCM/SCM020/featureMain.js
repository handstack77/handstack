require('syn');

const addDays = (dateText, days) => {
    const date = new Date(`${dateText}T00:00:00Z`);
    date.setUTCDate(date.getUTCDate() + days);
    return date.toISOString().slice(0, 10);
};

const readRows = (parameters, name) => JSON.parse($array.getValue(parameters, name));

const sortByLevel = (items, boms) => {
    const levels = new Map();
    const visit = (itemCode, level, parents) => {
        if (parents.includes(itemCode)) {
            throw new Error(`BOM이 순환합니다: ${[...parents, itemCode].join(' → ')}`);
        }

        levels.set(itemCode, Math.max(levels.get(itemCode) ?? 0, level));
        boms.filter((bom) => bom.ParentItem == itemCode).forEach((bom) => visit(bom.ChildItem, level + 1, [...parents, itemCode]));
    };
    items.forEach((item) => visit(item.ItemCode, 0, []));
    return items.map((item) => ({ ...item, Level: levels.get(item.ItemCode) })).sort((left, right) => left.Level - right.Level || left.ItemCode.localeCompare(right.ItemCode));
};

const allocate = (netQty, sources) => {
    const totalShare = sources.reduce((sum, source) => sum + Number(source.ShareRate), 0);
    return sources.map((source) => {
        const shareQty = netQty * Number(source.ShareRate) / totalShare;
        const orderQty = Math.max(Number(source.MinOrderQty), Math.ceil(shareQty / Number(source.LotSize)) * Number(source.LotSize));
        return { ...source, OrderQty: orderQty };
    });
};

module.exports = {
    GF01: (callback, moduleID, parameters, dataContext) => {
        const requiredDate = $array.getValue(parameters, 'RequiredDate');
        if (/^\d{4}-\d{2}-\d{2}$/.test(requiredDate) == false) {
            throw new Error('필요일을 입력하세요');
        }

        const boms = readRows(parameters, 'Boms');
        const supplies = readRows(parameters, 'Supplies');
        const items = sortByLevel(readRows(parameters, 'Items'), boms);
        const demands = new Map(items.map((item) => [item.ItemCode, { qty: Number(item.DemandQty), date: requiredDate }]));
        const lines = [];

        for (const item of items) {
            const demand = demands.get(item.ItemCode);
            const available = Number(item.OnHand) + Number(item.ScheduledQty) - Number(item.AllocatedQty);
            const netQty = Math.max(0, demand.qty + Number(item.SafetyStock) - available);
            if (netQty == 0) {
                continue;
            }

            const common = { ItemCode: item.ItemCode, BomLevel: item.Level, GrossQty: demand.qty, AvailableQty: available, NetQty: netQty, RequiredDate: demand.date };
            const isMake = item.ItemType != 'RM';
            const sources = isMake
                ? [{ SiteCode: 'P001', ShareRate: 100, MinOrderQty: 1, LotSize: 1, LeadTimeDays: item.LeadTimeDays, UnitCost: 0 }]
                : supplies.filter((supply) => supply.ItemCode == item.ItemCode && supply.Status == 'ACTIVE' && Number(supply.ShareRate) > 0);

            if (sources.length == 0) {
                lines.push({ ...common, SupplyType: 'BUY', SiteCode: '', OrderQty: netQty, LeadTimeDays: 0, OrderDate: demand.date, UnitCost: 0 });
                continue;
            }

            for (const source of allocate(netQty, sources)) {
                const orderDate = addDays(demand.date, -Number(source.LeadTimeDays));
                lines.push({ ...common, SupplyType: isMake ? 'MAKE' : 'BUY', SiteCode: source.SiteCode, OrderQty: source.OrderQty, LeadTimeDays: Number(source.LeadTimeDays), OrderDate: orderDate, UnitCost: Number(source.UnitCost) });
                if (isMake) {
                    for (const bom of boms.filter((row) => row.ParentItem == item.ItemCode)) {
                        const child = demands.get(bom.ChildItem);
                        child.qty += source.OrderQty * Number(bom.Qty);
                        child.date = child.date < orderDate ? child.date : orderDate;
                    }
                }
            }
        }

        if (lines.length == 0) {
            throw new Error('부족한 품목이 없어 만들 계획이 없습니다');
        }

        callback(null, { DataTable1: [{ LineCount: lines.length, LinesJson: JSON.stringify(lines) }] });
    }
};

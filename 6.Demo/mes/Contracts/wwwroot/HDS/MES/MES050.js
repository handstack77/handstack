'use strict';
let $MES050 = {
    prop: {
        checkItems: [],
        isAnalyzing: false
    },

    hook: {
        pageLoad() {
            $demo.start('mes', () => {
                const showError = syn.$w.serviceClientException;
                syn.$w.serviceClientException = (title, message, stack) => {
                    if ($this.prop.isAnalyzing == false) {
                        showError(title, message, stack);
                        return;
                    }

                    syn.$l.get('lblAnalysisError').textContent = $demo.errorMessage(stack || message);
                    $this.method.showAnalysis(false);
                };
                $this.method.load();
            });
        }
    },

    event: {
        btnAnalyze_click() {
            $this.method.analyze();
        },

        async btnSave_click() {
            const texts = [1, 2, 3, 4, 5].map((no) => syn.$l.get(`txtValue${no}`).value.trim());
            if (texts.some((text) => text == '' || Number.isFinite(Number(text)) == false)) {
                syn.$w.alert('측정값 5개를 모두 숫자로 입력하세요');
                return;
            }

            const values = { CheckItemCode: syn.$l.get('ddlCheckItemCode').value };
            texts.forEach((text, index) => values[`Value${index + 1}`] = text);
            const result = await $demo.call({ functionID: 'MD01', values, outputs: ['Form'] });
            if (result) {
                syn.$w.notify('success', `부분군 ${result[0].LastGroupNo}번을 등록했습니다`);
                $this.method.analyze();
            }
        }
    },

    method: {
        async load() {
            const [items] = await $demo.call({ functionID: 'LD01', outputs: ['Grid'] }) || [[]];
            $this.prop.checkItems = items;
            const select = syn.$l.get('ddlCheckItemCode');
            select.replaceChildren(...items.map((item) => new Option(`${item.CheckItemName} (${item.ProcessName})`, item.CheckItemCode)));
            syn.$l.addEvent(select, 'change', () => $this.method.analyze());
            await $this.method.analyze();
        },

        async analyze() {
            const item = $this.prop.checkItems.find((checkItem) => checkItem.CheckItemCode == syn.$l.get('ddlCheckItemCode').value);
            syn.$l.get('lblSpec').textContent = `규격 ${item.LowerSpec} ~ ${item.UpperSpec} ${item.Unit}, 목표 ${item.TargetValue} ${item.Unit}`;
            for (const no of [1, 2, 3, 4, 5]) {
                syn.$l.get(`txtValue${no}`).value = item.TargetValue;
            }

            $this.prop.isAnalyzing = true;
            const result = await $demo.call({ functionID: 'GF01', commandType: 'F', values: { CheckItemCode: item.CheckItemCode }, outputs: ['Grid', 'Form'] });
            if (result == null) {
                return;
            }

            $this.method.showAnalysis(true);

            const [points, summary] = result;
            syn.$l.get('lblCp').textContent = summary.Cp;
            syn.$l.get('lblCpk').textContent = summary.Cpk;
            syn.$l.get('lblPpk').textContent = summary.Ppk;
            syn.$l.get('lblViolation').textContent = summary.ViolationCount;
            syn.$l.get('lblJudgement').textContent = summary.Judgement;
            syn.uicontrols.$echarts.setValue('chtMean', points);
            syn.uicontrols.$echarts.setValue('chtRange', points);
            syn.uicontrols.$opengrid.setValue('grdPoint', points);
        },

        showAnalysis(isSuccess) {
            $this.prop.isAnalyzing = false;
            syn.$w.domainTransactionLoaderEnd?.();
            syn.$l.get('divPythonNotice').classList.toggle('hidden', isSuccess);
            syn.$l.get('divAnalysis').classList.toggle('hidden', isSuccess == false);
            if (isSuccess == false) {
                syn.uicontrols.$opengrid.clear('grdPoint');
            }
        }
    }
};

interface Meaning {
  status?: string;
  explanation?: string;
}

// Пороги швидкості вітру задані за спаданням для вибору відповідної категорії Бофорта.
const beaufort: [number, string][] = [
  [32.7, 'Вітер ураганної сили'],
  [28.5, 'Жорстокий шторм'],
  [24.5, 'Сильний шторм'],
  [20.8, 'Шторм'],
  [17.2, 'Дуже сильний вітер'],
  [13.9, 'Сильний вітер'],
  [10.8, 'Свіжий вітер'],
  [8, 'Чималий вітер'],
  [5.5, 'Помірний вітер'],
  [3.4, 'Слабкий вітер'],
  [1.6, 'Легкий вітер'],
  [0.3, 'Ледь відчутний вітер'],
  [0, 'Штиль'],
];

// Словесні характеристики доповнюють придатні значення без зміни самих метеоданих.
export function metricMeaning(key: string, value: number | null | undefined): Meaning | undefined {
  if (value == null || !Number.isFinite(value) || value < 0) return;
  switch (key) {
    case 'windSpeed':
      return { status: beaufort.find(([limit]) => Math.round(value * 10) / 10 >= limit)?.[1] };
    case 'seaLevelPressure':
      if (value === 0) return;
      return {
        explanation:
          'Тиск приведено до рівня моря для порівняння між місцями. Стандартний орієнтир: 1 013,25 гПа.',
      };
    case 'visibility':
      return {
        explanation: 'Приблизна відстань, на якій можна розрізнити об’єкти по горизонталі.',
      };
  }
}

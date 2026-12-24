### Especificación Técnica y Funcional del Registro gpr3 (RBX) en Arquitectura x64

El diseño de un lenguaje de programación o ensamblador de alto nivel requiere una clara separación entre la sintaxis expuesta al desarrollador (Frontend) y los mecanismos físicos y de codificación dictados por el microprocesador (Backend). Dentro de la arquitectura x64 (AMD64 / Intel 64), el registro de propósito general asignado sintácticamente como  **gpr3**  se corresponde con el registro base histórico ( *Base Register* , tradicionalmente denominado RBX, EBX, BX, BL o BH).  
Este documento establece la especificación técnica completa para  **gpr3** , analizando tanto su interfaz sintáctica basada en rangos explícitos de bits como su codificación de silicio, usos implícitos en instrucciones especiales y su rol en la preservación de estado según las convenciones ABI.

#### 1\. Frontend: Interfaz Sintáctica y Modelo de Subregistros

La sintaxis del lenguaje abstrae las nomenclaturas históricas inconsistentes (RBX, EBX, BX, BL, BH) mediante una notación uniforme fundada en el identificador base  **gpr3**  y un especificador de ancho o rango de bits.

##### 1.1 Mapeo de Subregistros

El registro  **gpr3**  expone cinco niveles de acceso explícitos según la precisión requerida por la operación:  
Sintaxis Propuesta,Ancho de Bits,Registro x64 Tradicional,Rango de Bits Afectado,Descripción Sintáctica  
gpr3  (o gpr3:64),64 bits,RBX,63..0,Registro completo de 64 bits para direccionamiento de memoria y datos de ancho completo.  
gpr3:32,32 bits,EBX,31..0,Porción de 32 bits inferiores con extensión a cero automática en el silicio.  
gpr3:16,16 bits,BX,15..0,Porción de 16 bits inferiores (palabra).  
gpr3:8,8 bits,BL,7..0,Byte inferior.  
gpr3:8..15,8 bits,BH,15..8,Byte alto heredado (direccionable solo en ausencia del prefijo REX).

##### 1.2 Homogeneidad y Legibilidad en el Código Fuente

Al eliminar el prefijo E (extendido a 32 bits) y la R (extendido a 64 bits), el programador opera con  **gpr3**  aplicando los mismos principios de indexación que en gpr0, gpr1 o gpr2. El especificador :rango visibiliza la semántica de la instrucción y simplifica el análisis de tipos en el compilador.

#### 2\. Backend: Codificación Binaria y Reglas de Silicio

La capa de backend del ensamblador traduce las expresiones sintácticas sobre gpr3 a las estructuras de código máquina y respeta las restricciones físicas impuestas por la arquitectura x64.

##### 2.1 Codificación Binaria Interna

En la codificación de código máquina x64, dentro de los campos reg o r/m del byte ModR/M (así como en el byte SIB), el registro gpr3 se representa mediante la secuencia de 3 bits  **011**  (índice 3).

##### 2.2 Modificación de Bits y Extensión a Cero

Al escribir datos en los subregistros de gpr3, la unidad aritmético-lógica (ALU) aplica los siguientes comportamientos:

* **Escritura en**  **gpr3:32** : Al modificar la porción de 32 bits, la CPU  **extiende automáticamente a cero**  los 32 bits superiores (63..32). Esto previene dependencias de datos parciales ( *false dependencies* ) en el motor de ejecución fuera de orden.  
* **Escritura en**  **gpr3:16**  **y**  **gpr3:8** : Las escrituras sobre 16 o 8 bits  **preservan intactos**  los bits superiores no modificados (48 o 56 bits respectivamente).  
* **Restricción del byte alto (**  **gpr3:8..15**  **)** : El acceso al byte alto BH mediante gpr3:8..15 es incompatible con la presencia de un prefijo REX en la instrucción. Si el compilador genera un prefijo REX para acceder a características de 64 bits o registros extendidos en la misma instrucción, el acceso a gpr3:8..15 queda prohibido a nivel de código máquina.

#### 3\. Usos Implícitos en Instrucciones de Hardware

A diferencia de los registros puramente ortogonales, la arquitectura x64 reserva a gpr3 para funciones fijas en varias instrucciones clave de entero y sistema:

1. **Traducción de Tablas (**  **XLAT**  **/**  **XLATB**  **)** : La instrucción heredada XLAT utiliza gpr3 (RBX, EBX o BX) como el puntero base implícito que contiene la dirección de memoria de la tabla de traducción. El byte gpr0:8 (AL) sirve como índice de desplazamiento dentro de dicha tabla.  
2. **Consulta de Identificación y Características del Procesador (**  **CPUID**  **)** : Tras ejecutar la instrucción CPUID, el procesador retorna información fundamental de características del sistema en gpr3:32 (EBX), junto con gpr0:32, gpr1:32 y gpr2:32. Por ejemplo, en la consulta de cadena del fabricante (función EAX=0), EBX devuelve los primeros 4 caracteres ASCII de la firma ("Genu" en Intel, "Auth" en AMD).  
3. **Operaciones Atómicas de Doble Ancho (**  **CMPXCHG8B**  **/**  **CMPXCHG16B**  **)** : En las instrucciones de comparación e intercambio atómico de 64 o 128 bits, si la comparación entre RDX:RAX y la memoria resulta exitosa, el hardware escribe atómicamente en memoria el valor almacenado en el par de registros  **gpr1:gpr3**  (RCX:RBX).  
4. **Direccionamiento Base en Código de 16 bits (Legado)** : En modos de direccionamiento de 16 bits, gpr3:16 (BX) era uno de los dos únicos registros (junto con BP) habilitados para actuar como registro base BX \+ SI o BX \+ DI.

#### 4\. Rol en la Convención de Llamadas (ABI)

Una de las diferencias más críticas entre gpr3 y registros como gpr0, gpr1 o gpr2 radica en su comportamiento durante la ejecución de funciones:

* **Registro Conservado por el Callee (**  ***Callee-Saved / Non-Volatile***  **)** : Tanto la convención de llamadas  **System V AMD64 ABI**  (utilizada en Linux, macOS y BSD) como la  **Microsoft x64 Calling Convention**  (en Windows) clasifican a gpr3 (RBX) como un registro no volátil.  
* **Implicación para el Compilador** : Si una función modifica gpr3, debe preservar su valor original en la pila (vía PUSH gpr3 en el prólogo de la función) y restaurarlo antes de retornar (vía POP gpr3 en el epílogo). Esto convierte a gpr3 en la ubicación ideal para almacenar variables locales de larga duración a lo largo de llamadas a subrutinas.

#### 5\. Cuadro Resumen de Especificación de gpr3

Dimensión,Especificación Técnica de gpr3  
Identificador Sintáctico,"gpr3 (con sufijos de tamaño :32, :16, :8, :8..15)"  
Registro Físico x64,RBX / EBX / BX / BL / BH  
Código Binario (ModR/M),011 (3 decimal)  
Extensión a Cero,"Sí, automática en escrituras a gpr3:32 sobre bits 63..32"  
Usos Implícitos,"XLAT, retorno de CPUID, valor a escribir en CMPXCHG8B/16B"  
Preservación ABI,Preservado por el callee ( non-volatile ) en Windows y System V ABI  
